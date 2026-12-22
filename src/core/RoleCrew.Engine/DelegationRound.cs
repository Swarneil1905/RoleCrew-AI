using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RoleCrew.Domain;
using RoleCrew.EventStore;
using RoleCrew.Policy;
using RoleCrew.Runtimes;
using Usage = RoleCrew.Runtimes.Usage;

namespace RoleCrew.Engine;

// The caller owns the lead session and its approved read-only dispatch preview.
public sealed record ReadOnlyParticipant(string AgentId, IAgentSession Session, string PreviewId);
// The worker packet is built per handoff, so the caller supplies only its destination, prices and budgets.
public sealed record ReadOnlyWorker(string AgentId, IAgentSession Session, DispatchRequest Destination)
{
    internal string ReviewContext { get; init; } = "";
}
public sealed record HandoffResult(string HandoffId, string ArtifactId, string Reply);
// Shows the owner the exact packet and destination. Returns the consent scope, or null to reject.
public delegate Task<string?> HandoffConsent(DispatchPreview preview, CancellationToken ct);

public sealed class DelegationRound(SqliteEventStore store, TimeProvider clock, Func<string> nextId, ArtifactStore artifacts,
    DispatchPolicy policy, HandoffConsent consent, Action<DispatchPreview>? prepared = null,
    Func<AttemptLease, DispatchPreview, Usage, CancellationToken, Task>? onWorkerUsage = null, Func<DispatchPreview, bool>? allowModel = null)
{
    // Keep existing worker IDs intact. Read follow-ups share the same handoff, with a distinct attempt per packet.
    internal static string? WorkerHandoff(string turn)
    {
        if (turn.StartsWith("worker-", StringComparison.Ordinal)) return turn[7..];
        if (!turn.StartsWith("review-", StringComparison.Ordinal)) return null;
        var separator = turn.IndexOf('-', 7);
        return separator > 7 && int.TryParse(turn.AsSpan(7, separator - 7), out _) ? turn[(separator + 1)..] : null;
    }

    public async Task RunAsync(string run, string goal, ReadOnlyParticipant lead, ReadOnlyWorker worker, CancellationToken ct)
    {
        if (lead.AgentId == worker.AgentId || ReferenceEquals(lead.Session, worker.Session))
            throw new ArgumentException("A handoff needs two different participants.");
        string? reply = null;
        async Task<string> Delegate(AttemptLease sender, ToolCallStarted call)
        {
            var args = call.Args;
            if (args.ValueKind != JsonValueKind.Object ||
                !args.TryGetProperty("agentId", out var target) || target.ValueKind != JsonValueKind.String || target.GetString() != worker.AgentId ||
                !args.TryGetProperty("task", out var task) || task.ValueKind != JsonValueKind.String ||
                !args.TryGetProperty("inputs", out var inputs) || inputs.ValueKind != JsonValueKind.Array ||
                inputs.EnumerateArray().Any(i => i.ValueKind != JsonValueKind.String))
                throw new InvalidOperationException("Expected a text task for the configured worker.");
            var kind = "report";
            if (args.TryGetProperty("artifact", out var requested))
            {
                if (requested.ValueKind != JsonValueKind.String) throw new InvalidOperationException("Expected the artifact kind plan, report, diff or review.");
                kind = requested.GetString()!;
            }
            reply = (await HandoffAsync(sender, lead.AgentId, worker, call.ToolCallId, task.GetString()!,
                inputs.EnumerateArray().Select(i => i.GetString()!).ToArray(), kind, ct)).Reply;
            return reply;
        }

        await RunTurn(run, "lead-request", goal, lead, Delegate, ct);
        await RunTurn(run, "lead-reply", reply!, lead, null, ct);
    }

    // Runs one handoff inside the lead's active attempt. Nothing reaches the worker before the owner approves the final packet.
    public async Task<HandoffResult> HandoffAsync(AttemptLease sender, string leadAgent, ReadOnlyWorker worker, string handoffId,
        string task, IReadOnlyList<string> inputs, string kind, CancellationToken ct)
    {
        var run = sender.RunId;
        var lead = new ReadOnlyParticipant(leadAgent, null!, "");
        if (string.IsNullOrWhiteSpace(task)) throw new InvalidOperationException("Expected a text task for the configured worker.");
        if (!ArtifactStore.IsKind(kind)) throw new InvalidOperationException("Expected the artifact kind plan, report, diff or review.");
        // Inputs name artifacts already recorded in this run (the first record of an id wins). Their stored,
        // integrity-checked and schema-valid content travels with the task.
        var known = new Dictionary<string, string>();
        foreach (var e in store.Read(run).Where(e => e.Data.Type == "rolecrew.artifact.recorded"))
            known.TryAdd(e.Data.Payload.GetProperty("artifactId").GetString()!, e.Data.Payload.GetProperty("blobHash").GetString()!);
        var attached = new List<string>();
        foreach (var input in inputs)
        {
            if (!known.TryGetValue(input, out var inputHash)) throw new InvalidOperationException("Every input must be an artifact recorded in this run.");
            // Integrity, schema and decoded credential screening run now, with today's secrets, not only when stored.
            attached.Add(artifacts.ReadForForward(inputHash));
        }
        var packet = (attached.Count == 0 ? task : task + "\n\nInputs:\n" + string.Join('\n', attached)) + worker.ReviewContext;

        // The preview is built from the final packet. The owner approves these bytes and this destination.
        var authorized = await AuthorizeWorker(sender, worker, packet, attached.Count, ct);

        var workerTurn = "worker-" + handoffId;
        Write(sender, lead, "rolecrew.handoff.started", new { handoffId, fromAgent = leadAgent, toAgent = worker.AgentId, task, inputs });
        var startedSeq = store.LastSequence(run);
        // The lead stream stays suspended until the worker has actually finished.
        string reply;
        string artifactId;
        try
        {
            var step = 0;
            for (var attempt = 0; ; attempt++)
            {
                string? results = null;
                var turn = attempt == 0 ? workerTurn : $"review-{attempt}-{handoffId}";
                try
                {
                    reply = await RunTurn(run, turn, authorized.Request.Packet, new(worker.AgentId, worker.Session, authorized.PreviewId),
                        null, ct, authorized, packet => results = packet);
                }
                catch (ReplyFailure failure)
                {
                    authorized = await AuthorizeWorker(sender, worker, authorized.Request.Packet, attached.Count, ct, authorized, failure.Message);
                    continue;
                }
                if (results == null) break;
                if (++step > 8) throw new InvalidOperationException("The reviewer reached the file tool limit.");
                authorized = await AuthorizeWorker(sender, worker, results, attached.Count, ct);
            }
            var trace = new { runId = run, handoffId, fromAgent = leadAgent, toAgent = worker.AgentId,
                workerTurnId = workerTurn, fromSeq = startedSeq, toSeq = store.LastSequence(run) };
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
            var handoff = Event(sender, lead, "rolecrew.handoff.completed", new { handoffId,
                artifactId = (string?)null, status = cancelled ? "cancelled" : "failed" });
            store.TryFailReadOnly(sender, cancelled ? "run.cancelled" : "handoff.failed", cancelled, handoff,
                budgetStop: (error as DispatchBudgetExceededException)?.Message);
            throw;
        }
        Write(sender, lead, "rolecrew.handoff.completed", new { handoffId, artifactId, status = "completed" });
        return new(handoffId, artifactId, reply);
    }

    private async Task<DispatchPreview> AuthorizeWorker(AttemptLease sender, ReadOnlyWorker worker, string packet, int attachments, CancellationToken ct,
        DispatchPreview? retry = null, string? issue = null)
    {
        var run = sender.RunId;
        var preview = retry != null ? policy.PrepareRetry(retry) :
            policy.Prepare(worker.Destination with { RunId = run, AgentId = worker.AgentId, Packet = packet });
        if (JsonEncodedText.Encode(preview.Request.Packet).EncodedUtf8Bytes.Length > 768 * 1024)
            throw new InvalidOperationException("The worker packet exceeds the preview size limit.");
        var approval = ApprovalEvent(preview, attachments);
        if (retry != null) store.CheckBudget(preview);
        if (issue != null) approval = ReplyFailure.RetryApproval(approval, issue);
        prepared?.Invoke(preview);
        store.PublishDispatch(run, PreviewEvent(preview), approval, "running");
        // Every exit other than approval settles the pending approval and the run (a rejection cancels the run).
        void Settle(string note)
        {
            try { store.RejectDispatch(run, preview.PreviewId, approval, note); }
            catch (InvalidOperationException) { /* Already settled. */ }
        }
        string? scope;
        var automatic = retry == null && allowModel?.Invoke(preview) == true;
        try { scope = automatic ? preview.ConsentScope : await consent(preview, ct); }
        catch { Settle("The handoff was not answered."); throw; }
        if (scope == null)
        {
            Settle("Owner rejected the handoff.");
            throw new InvalidOperationException("The owner rejected the handoff packet.");
        }
        var lease = store.Snapshot(run).Turns.SingleOrDefault(t => t.LeaseId == sender.LeaseId);
        if (lease is not { Status: "active" } || lease.Expires <= clock.GetUtcNow())
        {
            Settle("The lead's attempt expired before the packet was approved.");
            throw new InvalidOperationException("The lead's attempt expired before the packet was approved.");
        }
        DispatchPreview authorized;
        try { authorized = store.ApproveDispatch(preview.PreviewId, scope, approval, null, automatic, null); }
        catch (DispatchBudgetExceededException) when (retry != null) { throw; }
        catch (DispatchBudgetExceededException ex) { Settle(ex.Message); throw; }
        catch { Settle("The consent did not cover this packet."); throw; }
        var sent = authorized.Request.Packet;
        if (authorized.PreviewId != preview.PreviewId || authorized.PacketHash != preview.PacketHash ||
            Digest(sent) != preview.PacketHash || sent != preview.Request.Packet)
            throw new InvalidOperationException("The authorized packet differs from the one shown to the owner.");

        return authorized;
    }

    private static JsonElement PreviewEvent(DispatchPreview preview)
    {
        var p = preview.Request;
        return JsonSerializer.SerializeToElement(new { previewId = preview.PreviewId, agentId = p.AgentId, provider = p.Provider, model = p.Model,
            packetHash = preview.PacketHash, estTokensIn = preview.EstTokensIn, estTokensOut = preview.EstTokensOut,
            estUsd = preview.EstUsd?.ToString(CultureInfo.InvariantCulture), consent = "Review required", rule = (string?)null,
            packet = p.Packet, endpoint = p.Endpoint, consentScope = preview.ConsentScope });
    }

    // One-time decision: no savable rule, so a saved crew rule can never approve a handoff packet.
    private static JsonElement ApprovalEvent(DispatchPreview preview, int attachments) =>
        JsonSerializer.SerializeToElement(new { approvalId = preview.PreviewId, previewId = preview.PreviewId, agentId = preview.Request.AgentId,
            kind = "spawn",
            // Fixed text: the destination and packet are shown by the preview, never spliced into this line.
            detail = attachments == 0 ? "Send the task to the worker agent" : $"Send the task and {attachments} attached artifact{(attachments == 1 ? "" : "s")} to the worker agent",
            files = Array.Empty<string>(), estUsd = preview.EstUsd?.ToString(CultureInfo.InvariantCulture),
            rule = "Review this packet and destination before it is sent.", savableRuleId = (string?)null });

    private async Task<string> RunTurn(string run, string turnId, string input, ReadOnlyParticipant who,
        Func<AttemptLease, ToolCallStarted, Task<string>>? delegateCall, CancellationToken ct, DispatchPreview? workerDispatch = null,
        Action<string>? continueWorker = null)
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
        var files = new TurnTools(turnId);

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
                if (workerDispatch != null && item is ToolCallStarted fileCall && !WorkspaceTools.Handles(fileCall.Name))
                    throw new InvalidOperationException("A reviewer can only read files.");
                if (workerDispatch != null && files.Record(item) is { } tool)
                {
                    Write(lease, who, tool.Type, tool.Payload);
                    continue;
                }
                switch (item)
                {
                    case ToolResultsReady continuation when continueWorker != null:
                        continueWorker(continuation.NextPacket);
                        break;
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
                        if (workerDispatch == null)
                        {
                            RecordUsage(lease, who, usage);
                            break;
                        }
                        // A local worker reports token counts without a dollar amount. Its approved zero rates determine the cost.
                        if (usage is { ReportedUsd: null, TokensIn: not null, TokensOut: not null } &&
                            workerDispatch.Request is { InputUsdPerMillion: 0, OutputUsdPerMillion: 0 })
                            usage = usage with { ReportedUsd = 0m };
                        if (onWorkerUsage != null) await onWorkerUsage(lease, workerDispatch, usage, ct);
                        else
                        {
                            RecordUsage(lease, who, usage);
                            policy.Settle(workerDispatch.PreviewId, usage.TokensIn, usage.TokensOut, usage.ReportedUsd);
                        }
                        break;
                    case TurnEnded { Reason: StopReason.Completed }:
                        ended = true;
                        break;
                    case TurnEnded { Reason: StopReason.Cancelled }:
                        throw new OperationCanceledException("Participant cancelled its turn.", ct);
                    case TurnEnded stopped:
                        failureCode = stopped.ErrorCode ?? "runtime.interrupted";
                        if (ReplyFailure.Issue(who.AgentId, failureCode) is { } issue) throw new ReplyFailure(issue);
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
            store.TryFailReadOnly(lease, cancelled ? "run.cancelled" : failureCode, cancelled, replyIssue: (error as ReplyFailure)?.Message);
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
