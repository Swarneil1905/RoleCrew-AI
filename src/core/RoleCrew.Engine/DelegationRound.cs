using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RoleCrew.EventStore;
using RoleCrew.Runtimes;
using Usage = RoleCrew.Runtimes.Usage;

namespace RoleCrew.Engine;

// The caller owns both sessions and their approved read-only dispatch previews.
public sealed record ReadOnlyParticipant(string AgentId, IAgentSession Session, string PreviewId);

public sealed class DelegationRound(SqliteEventStore store, TimeProvider clock, Func<string> nextId, ArtifactStore artifacts)
{
    private const string WorkerTurn = "worker-reply";
    public async Task RunAsync(string run, string goal, ReadOnlyParticipant lead, ReadOnlyParticipant worker, CancellationToken ct)
    {
        if (lead.AgentId == worker.AgentId || ReferenceEquals(lead.Session, worker.Session))
            throw new ArgumentException("A handoff needs two different participants.");
        string? reply = null;
        async Task<string> Delegate(AttemptLease sender, ToolCallStarted call)
        {
            var args = call.Args;
            if (args.ValueKind != JsonValueKind.Object ||
                !args.TryGetProperty("agentId", out var target) || target.ValueKind != JsonValueKind.String || target.GetString() != worker.AgentId ||
                !args.TryGetProperty("task", out var task) || task.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(task.GetString()) ||
                !args.TryGetProperty("inputs", out var inputs) || inputs.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("Expected a text task for the configured worker.");
            var kind = "report";
            if (args.TryGetProperty("artifact", out var requested) &&
                (requested.ValueKind != JsonValueKind.String || !ArtifactStore.IsKind(kind = requested.GetString()!)))
                throw new InvalidOperationException("Expected the artifact kind plan, report, diff or review.");
            // Inputs name artifacts already recorded in this run; their content travels with the task.
            var known = store.Read(run).Where(e => e.Data.Type == "rolecrew.artifact.recorded")
                .ToDictionary(e => e.Data.Payload.GetProperty("artifactId").GetString()!, e => e.Data.Payload.GetProperty("blobHash").GetString()!);
            var attached = new List<string>();
            foreach (var input in inputs.EnumerateArray())
            {
                if (input.ValueKind != JsonValueKind.String || !known.TryGetValue(input.GetString()!, out var inputHash))
                    throw new InvalidOperationException("Every input must be an artifact recorded in this run.");
                attached.Add(artifacts.Read(inputHash));
            }
            var workerInput = attached.Count == 0 ? task.GetString()! : task.GetString() + "\n\nInputs:\n" + string.Join('\n', attached);
            Write(sender, lead, "rolecrew.handoff.started", new { handoffId = call.ToolCallId, fromAgent = lead.AgentId,
                toAgent = worker.AgentId, task = task.GetString(), inputs });
            var startedSeq = store.LastSequence(run);
            // The lead stream stays suspended until the worker has actually finished.
            string? artifactId = null;
            try
            {
                reply = await RunTurn(run, WorkerTurn, workerInput, worker, null, ct);
                var trace = new { runId = run, handoffId = call.ToolCallId, fromAgent = lead.AgentId, toAgent = worker.AgentId,
                    workerTurnId = WorkerTurn, fromSeq = startedSeq, toSeq = store.LastSequence(run) };
                var body = new JsonObject();
                if (kind == "report") { body["summary"] = reply; body["findings"] = new JsonArray(); }
                else
                {
                    try { body = JsonNode.Parse(reply) as JsonObject ?? throw new JsonException(); }
                    catch (JsonException) { throw new InvalidOperationException("The worker did not return a " + kind + " artifact."); }
                }
                body["kind"] = kind;
                body["trace"] = JsonSerializer.SerializeToNode(trace);
                var hash = artifacts.Put(JsonSerializer.SerializeToElement(body));
                artifactId = nextId();
                Write(sender, lead, "rolecrew.artifact.recorded", new { artifactId, kind, blobHash = hash });
            }
            catch (Exception error)
            {
                bool cancelled = error is OperationCanceledException;
                var handoff = Event(sender, lead, "rolecrew.handoff.completed", new { handoffId = call.ToolCallId,
                    artifactId = (string?)null, status = cancelled ? "cancelled" : "failed" });
                store.TryFailReadOnly(sender, cancelled ? "run.cancelled" : "handoff.failed", cancelled, handoff);
                throw;
            }
            Write(sender, lead, "rolecrew.handoff.completed", new { handoffId = call.ToolCallId, artifactId, status = "completed" });
            return reply;
        }

        await RunTurn(run, "lead-request", goal, lead, Delegate, ct);
        await RunTurn(run, "lead-reply", reply!, lead, null, ct);
    }

    private async Task<string> RunTurn(string run, string turnId, string input, ReadOnlyParticipant who,
        Func<AttemptLease, ToolCallStarted, Task<string>>? delegateCall, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var lease = store.Acquire(run, turnId, who.AgentId, who.PreviewId, TimeSpan.FromMinutes(5), AttemptEffect.ReadOnly);
        var text = new StringBuilder();
        string? messageId = null;
        string? toolId = null;
        string? result = null;
        bool acknowledged = false;
        bool ended = false;
        string failureCode = "runtime.protocol";

        void CloseMessage()
        {
            if (messageId == null) return;
            Write(lease, who, "message.completed", new { turnId, messageId });
            messageId = null;
        }

        try
        {
            await foreach (var item in who.Session.SendAsync(new(turnId, input), ct).WithCancellation(ct))
            {
                ct.ThrowIfCancellationRequested();
                if (ended) throw new InvalidOperationException("Received output after turn end.");
                if (item is not TextDelta) CloseMessage();
                switch (item)
                {
                    case TextDelta delta:
                        if (messageId != delta.MessageId)
                        {
                            CloseMessage();
                            messageId = delta.MessageId;
                            Write(lease, who, "message.started", new { turnId, messageId });
                        }
                        Write(lease, who, "message.delta", new { turnId, messageId, text = delta.Text });
                        text.Append(delta.Text);
                        break;
                    case ToolCallStarted call when delegateCall != null && toolId == null && call.Name == "delegate":
                        toolId = call.ToolCallId;
                        Write(lease, who, "tool.started", new { turnId, toolCallId = toolId, name = call.Name, argsDigest = Digest(call.Args.GetRawText()) });
                        result = await delegateCall(lease, call);
                        break;
                    case ToolCallCompleted done when done.Ok && done.ToolCallId == toolId && result != null && !acknowledged:
                        Write(lease, who, "tool.completed", new { turnId, toolCallId = toolId, name = "delegate",
                            resultDigest = Digest(result), ok = true });
                        acknowledged = true;
                        break;
                    case Usage usage:
                        RecordUsage(lease, who, usage);
                        break;
                    case TurnEnded { Reason: StopReason.Completed }:
                        ended = true;
                        break;
                    case TurnEnded { Reason: StopReason.Cancelled }:
                        throw new OperationCanceledException("Participant cancelled its turn.", ct);
                    case TurnEnded stopped:
                        failureCode = stopped.ErrorCode ?? "runtime.interrupted";
                        throw new InvalidOperationException("Participant did not complete its turn.");
                    default:
                        throw new InvalidOperationException("Unsupported action in a read-only delegation round.");
                }
            }
            if (!ended || (delegateCall != null && !acknowledged))
                throw new InvalidOperationException("Turn ended without the expected handoff or terminal event.");
            store.Complete(lease);
            return text.ToString();
        }
        catch (Exception error)
        {
            bool cancelled = error is OperationCanceledException;
            store.TryFailReadOnly(lease, cancelled ? "run.cancelled" : failureCode, cancelled);
            throw;
        }
    }

    private void RecordUsage(AttemptLease lease, ReadOnlyParticipant agent, Usage usage)
    {
        if (usage is { TokensIn: null, TokensOut: null, ReportedUsd: null }) return;
        if (usage.TokensIn == null || usage.TokensOut == null)
            throw new InvalidOperationException("The usage event requires both token counts.");
        Write(lease, agent, "rolecrew.usage.recorded", new { turnId = lease.TurnId, tokensIn = usage.TokensIn,
            tokensOut = usage.TokensOut, usd = usage.ReportedUsd?.ToString(CultureInfo.InvariantCulture),
            priceStatus = usage.ReportedUsd.HasValue ? "known" : "unknown" });
    }

    private void Write(AttemptLease lease, ReadOnlyParticipant agent, string type, object payload) =>
        store.AppendTurn(lease, store.LastSequence(lease.RunId), Event(lease, agent, type, payload));

    private EventData Event(AttemptLease lease, ReadOnlyParticipant agent, string type, object payload) =>
        new(nextId(), type, new("agent", agent.AgentId), clock.GetUtcNow(), JsonSerializer.SerializeToElement(payload),
            CausationId: lease.LeaseId);

    private static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
