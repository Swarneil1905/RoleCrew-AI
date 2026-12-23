using System.Globalization;
using System.Text.Json;
using RoleCrew.Domain;
using RoleCrew.EventStore;
using RoleCrew.Policy;
using RoleCrew.Runtimes;

namespace RoleCrew.Engine;

public sealed partial class RunService
{
    private readonly record struct Answer(ApprovalDecision Decision, string? Note = null);
    private sealed record Pending(AttemptLease Lease, TaskCompletionSource<Answer> Reply);
    private readonly Dictionary<string, Pending> pending = new();

    private string Workspace(string run) => store.Read(run).First().Data.Payload.GetProperty("workspace").GetString()!;
    // QA-10: a run on a plain folder works in its private git copy; null for a run on a repository.
    private string? PlainCopy(string run) => store.Read(run).First().Data.Payload is var created &&
        created.TryGetProperty("plainCopy", out var copy) && copy.ValueKind == JsonValueKind.String ? copy.GetString() : null;
    // Where agents read and writers branch: the private copy for a plain folder, else the folder itself.
    private string Repository(string run) => PlainCopy(run) ?? Workspace(run);

    private static JsonElement DispatchApproval(DispatchPreview preview, string workspace)
    {
        var p = preview.Request;
        // The packet, target, pricing and budget must all match. The random single-use
        // preview id and run id do not participate in this reusable owner grant.
        var rule = Digest(JsonSerializer.Serialize(new { p.CrewId, workspace, p.AgentId, p.Provider, p.Model,
            p.Endpoint, preview.PacketHash, p.MaxOutputTokens, p.InputUsdPerMillion, p.OutputUsdPerMillion,
            p.RunBudget, p.CrewBudget }));
        return JsonSerializer.SerializeToElement(new { approvalId = preview.PreviewId, previewId = preview.PreviewId,
            agentId = p.AgentId, kind = "every_step", detail = $"Send the instruction to {p.Model}",
            files = Array.Empty<string>(), estUsd = preview.EstUsd?.ToString(CultureInfo.InvariantCulture),
            rule = "Review this packet and destination before dispatch.", savableRuleId = rule });
    }

    private static string AutonomyName(AutonomyLevel level) => level switch
    {
        AutonomyLevel.WatchOnly => "watch-only",
        AutonomyLevel.ApproveEverything => "approve-everything",
        _ => "approve-key-steps",
    };

    // Runs recorded before autonomy existed keep the middle level.
    public static AutonomyLevel AutonomyFrom(JsonElement created) =>
        created.TryGetProperty("autonomy", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() switch
        {
            "watch-only" => AutonomyLevel.WatchOnly,
            "approve-everything" => AutonomyLevel.ApproveEverything,
            _ => AutonomyLevel.ApproveKeySteps,
        } : AutonomyLevel.ApproveKeySteps;

    public AutonomyLevel AutonomyOf(string run) => AutonomyFrom(store.Read(run).First().Data.Payload);

    // Only an approved Write-kind request counts: an approved command also records write intent.
    private static bool WriteApproved(IReadOnlyList<RoleCrew.EventStore.StoredEvent> events)
    {
        var approved = events.Where(e => e.Data.Type == "rolecrew.approval.decided" &&
            e.Data.Payload.GetProperty("decision").GetString() == "approve")
            .Select(e => e.Data.Payload.GetProperty("approvalId").GetString()).ToHashSet();
        return events.Any(e => e.Data.Type == "rolecrew.approval.requested" &&
            e.Data.Payload.TryGetProperty("kind", out var k) && k.GetString() == "write" &&
            approved.Contains(e.Data.Payload.GetProperty("approvalId").GetString()));
    }

    public IReadOnlyList<(string RunId, JsonElement Request, long Seq, DateTimeOffset At)> PendingInbox(string? run)
    {
        lock (gate)
        {
            return store.PendingInbox(run).Select(entry => (entry.RunId, entry.Request ??
                DispatchApproval(policy.GetPreview(entry.LegacyPreviewId!), Workspace(entry.RunId)), entry.Seq, entry.At)).ToArray();
        }
    }

    public IReadOnlyList<(string RunId, JsonElement Request, long Seq, DateTimeOffset At,
        string Decision, string? Note, DateTimeOffset DecidedAt, bool Automatic)> DecidedInbox(string? run, long offset)
        => store.DecidedInbox(run, offset);

    public IReadOnlyList<JsonElement> PendingApprovals(string run) => PendingInbox(run).Select(e => e.Request).ToArray();

    public void Decide(string id, string decision, string? note, string? consentScope, string? alwaysAllowRuleId)
    {
        if (decision is not ("approve" or "reject" or "edit") ||
            (decision != "approve" && alwaysAllowRuleId != null) || note?.Length > 100000 ||
            (decision == "edit" && string.IsNullOrWhiteSpace(note)))
            throw new ArgumentException("Choose a decision and enter the replacement instruction when editing.");
        lock (gate)
        {
            if (pending.TryGetValue(id, out var runtime))
            {
                if (alwaysAllowRuleId != null) throw new InvalidOperationException("This operation requires a one-time decision.");
                if (decision == "edit") Replace(id, note!, Preview(runtime.Lease.RunId), runtime.Lease);
                else
                {
                    // The writer receives the same scrubbed note the owner sees in the journal.
                    var safeNote = note == null ? null : store.Redact(note);
                    store.DecideRuntimeApproval(runtime.Lease, id, decision == "approve", safeNote);
                    runtime.Reply.SetResult(decision == "approve" ? new(ApprovalDecision.Approve) : new(ApprovalDecision.Reject, safeNote));
                }
                pending.Remove(id);
                return;
            }

            if (DecideHandoff(id, decision, note, consentScope, alwaysAllowRuleId)) return;
            // A question asked between turns (a stalled crew) is recovered from the journal, so it survives a restart.
            if (store.FindApproval(id) is { Kind: "ask_human", Status: "pending" } question)
            {
                if (decision == "edit") throw new ArgumentException("Answer approve to continue or reject to stop.");
                if (alwaysAllowRuleId != null) throw new InvalidOperationException("This question needs a one-time answer.");
                if (decision == "approve" && HuddleStrategy(store.RunCreated(question.Run)) is { } strategy)
                {
                    var request = store.PendingApprovals(question.Run).Single(p => p.GetProperty("approvalId").GetString() == id);
                    AnswerHuddleQuestion(question.Run, request, note, strategy);
                }
                else if (decision == "approve" && leases.ContainsKey(question.Run))
                {
                    store.AnswerOwnerQuestion(question.Run, id, true, note);
                }
                else if (decision == "approve")
                {
                    var prompt = Ledger.Brief(question.Run, string.IsNullOrWhiteSpace(note) ? "The owner says: continue." : "The owner says: " + note);
                    var next = policy.Prepare(Preview(question.Run).Request with { Packet = WithApprovedDiffs(question.Run, prompt) });
                    var followUp = DispatchApproval(next, Workspace(question.Run));
                    store.AnswerOwnerQuestion(question.Run, id, true, note, PreviewPayload(next), followUp);
                    ApplyModelPolicy(next, followUp);
                }
                else
                {
                    var stalled = store.PendingApprovals(question.Run).Any(p => p.GetProperty("approvalId").GetString() == id &&
                        p.GetProperty("detail").GetString() == StallQuestion);
                    store.AnswerOwnerQuestion(question.Run, id, false, note, end: stalled ? "stalled" : null);
                    if (cancellations.TryGetValue(question.Run, out var active)) _ = active.CancelAsync();
                }
                return;
            }
            var preview = policy.GetPreview(id);
            var run = preview.Request.RunId;
            if (store.RunState(run) != "awaiting_approval" || Preview(run).PreviewId != id || pending.Values.Any(x => x.Lease.RunId == run))
                throw new InvalidOperationException("This dispatch is no longer awaiting consent.");
            var requests = store.PendingApprovals(run);
            if (requests.Any(p => p.GetProperty("kind").GetString() == "ask_human"))
                throw new InvalidOperationException("Answer the pending owner question before dispatch.");
            var approval = requests.FirstOrDefault(p => p.GetProperty("approvalId").GetString() == id);
            if (approval.ValueKind == JsonValueKind.Undefined) approval = DispatchApproval(preview, Workspace(run));
            if (approval.TryGetProperty("replyIssue", out _) && (alwaysAllowRuleId != null || decision == "edit"))
                throw new InvalidOperationException("Retry this request once or stop the run.");
            switch (decision)
            {
                case "approve":
                    // Before consentScope was a separate field, clients sent the proof in note.
                    Launch(preview, consentScope ?? note ?? "", approval, alwaysAllowRuleId, automatic: false,
                        note: consentScope == null ? null : note);
                    break;
                case "reject": store.RejectDispatch(run, id, approval, note); break;
                case "edit": Replace(id, note!, preview, null); break;
            }
        }
    }

    private void Replace(string id, string instruction, DispatchPreview previous, AttemptLease? lease)
    {
        var run = previous.Request.RunId;
        var workspace = Workspace(run);
        var next = policy.Prepare(previous.Request with { Packet = instruction });
        var approval = DispatchApproval(next, workspace);
        store.EditApproval(run, id, instruction, lease, DispatchApproval(previous, workspace), PreviewPayload(next), approval);
        if (lease != null) _ = cancellations[run].CancelAsync();
        ApplyModelPolicy(next, approval);
    }

    private async Task<ApprovalDecision> HandlePermission(AttemptLease lease, DispatchPreview preview, PermissionRequested eventData,
        IAgentSession session, CancellationToken ct)
    {
        var kind = eventData.Kind == PermissionKind.EveryStep ? "every_step" : eventData.Kind.ToString().ToLowerInvariant();
        var step = eventData.Kind switch { PermissionKind.Write => GateStep.Write, PermissionKind.Command => GateStep.Command,
            PermissionKind.Spawn => GateStep.Spawn, PermissionKind.Budget => GateStep.Budget, _ => GateStep.Other };
        var answer = await AskAsync(lease, preview, step, kind, eventData.Detail, eventData.Paths, gated: true, ct,
            eventData.ProposalId == null ? null : lease.TurnId + "/" + eventData.ProposalId); // Same namespace as diff_updated.
        await session.RespondAsync(eventData.RequestId, answer.Decision, ct);
        return answer.Decision;
    }

    private static string RejectionDetail(PermissionRequested request)
    {
        if (request.Kind == PermissionKind.Write)
            return request.Paths.Count > 0
                ? $"You rejected the edit to {string.Join(", ", request.Paths)}, so the run stopped."
                : "You rejected the file edit, so the run stopped.";
        if (request.Kind != PermissionKind.Command) return "You rejected the request, so the run stopped.";

        // Codex sends a JSON object. Never show the whole transport payload as a command.
        var command = request.Detail.Trim();
        if (command.StartsWith('{'))
        {
            try
            {
                using var data = JsonDocument.Parse(command);
                command = data.RootElement.TryGetProperty("command", out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()! : "";
            }
            catch (JsonException) { command = ""; }
        }
        return string.IsNullOrWhiteSpace(command) ? "You rejected the command, so the run stopped."
            : $"You rejected the command “{command}”, so the run stopped.";
    }

    // One path for every owner question: journaled request, the crew's level (when gated), a pending
    // entry that Decide resolves, then the recorded decision. Run active, outside the gate lock.
    private async Task<Answer> AskAsync(AttemptLease lease, DispatchPreview preview, GateStep step, string kind,
        string detail, IReadOnlyList<string> files, bool gated, CancellationToken ct, string? proposalId = null, string? replyIssue = null)
    {
        var id = nextId(); // Runtime request identifiers may be reused across sessions.
        var reply = new TaskCompletionSource<Answer>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool auto;
        lock (gate)
        {
            ct.ThrowIfCancellationRequested();
            var events = store.Read(lease.RunId);
            var level = AutonomyFrom(events[0].Data.Payload);
            var firstWrite = step == GateStep.Write && !WriteApproved(events);
            auto = gated && !AutonomyGate.NeedsOwner(level, step, firstWrite);
            var request = JsonSerializer.SerializeToNode(new { approvalId = id, turnId = lease.TurnId,
                agentId = preview.Request.AgentId, previewId = preview.PreviewId, kind, detail,
                files, proposalId, estUsd = (string?)null, rule = "The runtime requires permission for this operation." })!;
            if (replyIssue != null) request["replyIssue"] = replyIssue;
            store.RequestRuntimeApproval(lease, JsonSerializer.SerializeToElement(request));
            // Still journaled and fenced like an owner approval; the note says the crew's level answered.
            if (auto) store.DecideRuntimeApproval(lease, id, true, $"Approved by the crew's autonomy level ({AutonomyName(level)}).", automatic: true);
            else pending.Add(id, new(lease, reply));
        }
        if (auto) return new(ApprovalDecision.Approve);
        try { return await reply.Task.WaitAsync(ct); }
        finally { lock (gate) pending.Remove(id); }
    }

    private (AttemptLease Lease, DispatchPreview Preview) Active(string run)
    {
        lock (gate)
            return leases.TryGetValue(run, out var lease) ? (lease, Preview(run)) : throw new InvalidOperationException("The run has no active turn.");
    }

    /// <summary>
    /// Called by the delegation path before it starts a worker. Gated by the crew's level (asks at approve key steps
    /// and approve everything). Returns true when the worker may start. Throws if the run has no active turn.
    /// </summary>
    public Task<bool> RequestSpawnAsync(string run, string agentId, string packetHash, CancellationToken ct)
    {
        var (lease, preview) = Active(run); // Throws now, not inside the task, when no turn is active.
        return Approved(AskAsync(lease, preview, GateStep.Spawn, "spawn", $"Start {agentId} with packet {packetHash}", [], gated: true, ct));
    }

    private static async Task<bool> Approved(Task<Answer> answer) => (await answer).Decision == ApprovalDecision.Approve;

    /// <summary>
    /// Ungated question to the owner, for requests that must always be answered by a person (for example ledger
    /// escalations). <paramref name="kind"/> is the wire approval kind. The answer arrives through Decide.
    /// </summary>
    public Task<bool> RequestOwnerAsync(string run, string kind, string detail, IReadOnlyList<string> files, CancellationToken ct)
    {
        var (lease, preview) = Active(run);
        return Approved(AskAsync(lease, preview, GateStep.Other, kind, detail, files, gated: false, ct));
    }
}
