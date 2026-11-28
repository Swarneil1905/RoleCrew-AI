using RoleCrew.EventStore;
using RoleCrew.Runtimes;

namespace RoleCrew.Engine;

// Delegation inside a live lead attempt. The Host RPC wiring for the crew MCP delegate tool comes with #38.
public sealed partial class RunService
{
    private sealed record HandoffAnswer(string PreviewId, string? Scope);
    private readonly Dictionary<string, TaskCompletionSource<HandoffAnswer>> handoffs = new();

    // Starts one handoff from the lead's active read-only attempt. The owner approves the exact final packet
    // (task plus expanded input artifacts) through approvals.decide; only those bytes reach the worker.
    // The worker agent id is ollama:<model>, matching the models this core can run today.
    public async Task<HandoffResult> DelegateAsync(string run, AttemptLease leadLease, string agentId, string task,
        IReadOnlyList<string> inputs, string artifactKind, CancellationToken ct)
    {
        var turn = leadLease.RunId == run ? store.Snapshot(run).Turns.SingleOrDefault(t => t.LeaseId == leadLease.LeaseId && t.Status == "active") : null;
        if (turn == null) throw new InvalidOperationException("Delegate from the lead's active attempt.");
        if (!agentId.StartsWith("ollama:", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(agentId[7..]))
            throw new ArgumentException("Choose a local worker using ollama:<model>.");
        var lead = policy.GetPreview(turn.Preview).Request;
        var selection = new ModelSelection("ollama", agentId[7..], "http://localhost:11434", 4096);
        var destination = lead with { AgentId = agentId, Provider = selection.Provider, Model = selection.Model, Endpoint = selection.Endpoint,
            Packet = "", MaxOutputTokens = selection.MaxOutputTokens, InputUsdPerMillion = 0, OutputUsdPerMillion = 0 };
        var answer = new TaskCompletionSource<HandoffAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Registered before the packet is published so an early owner decision cannot start a separate run.
        lock (gate)
        {
            if (!handoffs.TryAdd(run, answer)) throw new InvalidOperationException("Answer the pending handoff before starting another.");
        }
        try
        {
            await using var session = new LazySession(async token =>
                await runtimeFactory(selection).StartSessionAsync(new(agentId), token));
            var round = new DelegationRound(store, TimeProvider.System, () => Guid.NewGuid().ToString("N"), Artifacts, policy, async (preview, token) =>
            {
                var decided = await answer.Task.WaitAsync(token);
                return decided.PreviewId == preview.PreviewId ? decided.Scope : throw new InvalidOperationException("The decision was for a different packet.");
            });
            return await round.HandoffAsync(leadLease, turn.Agent, new(agentId, session, destination), Guid.NewGuid().ToString("N"),
                task, inputs, artifactKind, ct);
        }
        finally { lock (gate) handoffs.Remove(run); }
    }

    // Called from approvals.decide. Returns true when the decision answered a pending handoff packet.
    private bool DecideHandoff(string id, string decision, string? note, string? consentScope, string? alwaysAllowRuleId)
    {
        string run;
        try { run = policy.GetPreview(id).Request.RunId; }
        catch (InvalidOperationException) { return false; }
        if (!handoffs.TryGetValue(run, out var slot)) return false;
        if (alwaysAllowRuleId != null || decision == "edit")
            throw new InvalidOperationException("A handoff packet needs a one-time approve or reject decision.");
        slot.TrySetResult(new(id, decision == "approve" ? consentScope ?? note ?? "" : null));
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
