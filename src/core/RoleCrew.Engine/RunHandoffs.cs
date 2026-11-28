using System.Text.Json;
using RoleCrew.EventStore;
using RoleCrew.Runtimes;

namespace RoleCrew.Engine;

// Delegation inside a live lead attempt. The Host RPC wiring for the crew MCP delegate tool comes with #38.
public sealed partial class RunService
{
    private sealed class HandoffSlot { public string? PreviewId; public readonly TaskCompletionSource<string?> Answer = new(TaskCreationOptions.RunContinuationsAsynchronously); }
    private readonly Dictionary<string, HandoffSlot> handoffs = new();
    private static readonly System.Text.RegularExpressions.Regex ModelName = new(@"^[A-Za-z0-9][A-Za-z0-9._:/-]{0,127}\z",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Handoff packets are published as a one-time approval whose id is its preview id and that offers no saved rule.
    private static HashSet<string> HandoffPreviewIds(IEnumerable<StoredEvent> events) => events
        .Where(e => e.Data.Type == "rolecrew.approval.requested" && e.Data.Payload.TryGetProperty("previewId", out var preview) &&
            e.Data.Payload.TryGetProperty("approvalId", out var approval) && approval.ValueKind == JsonValueKind.String && preview.ValueKind == JsonValueKind.String &&
            approval.GetString() == preview.GetString() &&
            (!e.Data.Payload.TryGetProperty("savableRuleId", out var rule) || rule.ValueKind == JsonValueKind.Null))
        .Select(e => e.Data.Payload.GetProperty("approvalId").GetString()!).ToHashSet();

    // Starts one handoff from the lead's active read-only attempt. The owner approves the exact final packet
    // (task plus expanded input artifacts) through approvals.decide; only those bytes reach the worker.
    // The worker agent id is ollama:<model>, matching the models this core can run today.
    public async Task<HandoffResult> DelegateAsync(string run, AttemptLease leadLease, string agentId, string task,
        IReadOnlyList<string> inputs, string artifactKind, CancellationToken ct)
    {
        var turn = leadLease.RunId == run ? store.Snapshot(run).Turns.SingleOrDefault(t => t.LeaseId == leadLease.LeaseId && t.Status == "active") : null;
        if (turn == null) throw new InvalidOperationException("Delegate from the lead's active attempt.");
        if (!agentId.StartsWith("ollama:", StringComparison.Ordinal) || !ModelName.IsMatch(agentId[7..]))
            throw new ArgumentException("Choose a local worker using ollama:<model> with letters, digits and . _ : / - only.");
        var lead = policy.GetPreview(turn.Preview).Request;
        var selection = new ModelSelection("ollama", agentId[7..], "http://localhost:11434", 4096);
        var destination = lead with { AgentId = agentId, Provider = selection.Provider, Model = selection.Model, Endpoint = selection.Endpoint,
            Packet = "", MaxOutputTokens = selection.MaxOutputTokens, InputUsdPerMillion = 0, OutputUsdPerMillion = 0 };
        var slot = new HandoffSlot();
        // Registered before the packet is published so an early owner decision cannot start a separate run.
        lock (gate)
        {
            if (!handoffs.TryAdd(run, slot)) throw new InvalidOperationException("Answer the pending handoff before starting another.");
        }
        try
        {
            await using var session = new LazySession(async token =>
                await runtimeFactory(selection).StartSessionAsync(new(agentId), token));
            var round = new DelegationRound(store, TimeProvider.System, () => Guid.NewGuid().ToString("N"), Artifacts, policy,
                (_, token) => slot.Answer.Task.WaitAsync(token), preview => { lock (gate) slot.PreviewId = preview.PreviewId; });
            return await round.HandoffAsync(leadLease, turn.Agent, new(agentId, session, destination), Guid.NewGuid().ToString("N"),
                task, inputs, artifactKind, ct);
        }
        finally { lock (gate) handoffs.Remove(run); }
    }

    // Called from approvals.decide. Returns true when the decision answered the pending handoff packet.
    // Other packets of a handoff are never launched as ordinary runs, and a wrong id never consumes the slot.
    private bool DecideHandoff(string id, string decision, string? note, string? consentScope, string? alwaysAllowRuleId)
    {
        string run;
        try { run = policy.GetPreview(id).Request.RunId; }
        catch (InvalidOperationException) { return false; }
        if (!HandoffPreviewIds(store.Read(run)).Contains(id)) return false;
        if (!handoffs.TryGetValue(run, out var slot) || slot.PreviewId != id)
            throw new InvalidOperationException("This handoff packet is no longer waiting for your decision.");
        if (alwaysAllowRuleId != null || decision == "edit")
            throw new InvalidOperationException("A handoff packet needs a one-time approve or reject decision.");
        if (!slot.Answer.TrySetResult(decision == "approve" ? consentScope ?? note ?? "" : null))
            throw new InvalidOperationException("This handoff packet was already decided.");
        return true;
    }

    // Starts the worker session only after the owner has authorized the packet.
    private sealed class LazySession(Func<CancellationToken, Task<IAgentSession>> start) : IAgentSession
    {
        private IAgentSession? session;
        public async IAsyncEnumerable<RuntimeEvent> SendAsync(TurnInput input, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            session ??= await start(ct);
            await foreach (var item in session.SendAsync(input, ct).WithCancellation(ct)) yield return item;
        }
        public Task RespondAsync(string requestId, ApprovalDecision decision, CancellationToken ct) =>
            session == null ? Task.CompletedTask : session.RespondAsync(requestId, decision, ct);
        public Task CancelAsync(CancellationToken ct) => session == null ? Task.CompletedTask : session.CancelAsync(ct);
        public ValueTask DisposeAsync() => session?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}
