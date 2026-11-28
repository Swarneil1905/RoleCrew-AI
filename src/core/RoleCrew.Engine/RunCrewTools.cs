using System.Collections.Concurrent;
using System.Text.Json;
using RoleCrew.CrewMcp;
using RoleCrew.EventStore;
using RoleCrew.Runtimes;

namespace RoleCrew.Engine;

// Crew MCP tools write the same wire events the engine does, as the agent that holds the live turn.
public sealed partial class RunService
{
    private sealed record CrewGrant(string Token, string LeaseId);
    private readonly ConcurrentDictionary<string, CrewGrant> crewTokens = new();
    private CrewMcpServer? crewServer;

    // Fields cannot capture this, so initialise once under the runtime's own guard.
    public CrewMcpServer Crew => LazyInitializer.EnsureInitialized(ref crewServer, () => new(new CrewHost(this)));

    // Set by the delegation path (#37) when a run has workers; absent means delegate is refused.
    public CrewDelegation? Delegation { get; set; }

    // The token for the run's live turn, to hand to the agent's MCP shim. Null when no turn is active.
    public string? CrewToken(string run) => crewTokens.GetValueOrDefault(run)?.Token;

    private void IssueCrewToken(AttemptLease lease, string agentId) =>
        crewTokens[lease.RunId] = new(Crew.Issue(new(lease.RunId, agentId, lease.TurnId, lease.LeaseId)), lease.LeaseId);

    // Only the turn that issued the grant may remove it; a relaunch's newer grant survives.
    private void RevokeCrewToken(AttemptLease? lease)
    {
        if (lease != null && crewTokens.GetValueOrDefault(lease.RunId) is { } grant && grant.LeaseId == lease.LeaseId
            && crewTokens.TryRemove(new(lease.RunId, grant))) Crew.Revoke(grant.Token);
    }

    private sealed class CrewHost(RunService svc) : ICrewToolHost
    {
        private static AttemptLease Lease(CrewScope s) => new(s.RunId, s.TurnId, s.LeaseId);

        private void Append(CrewScope s, string type, object payload)
        {
            lock (svc.gate)
                svc.store.AppendTurn(Lease(s), svc.store.LastSequence(s.RunId), new EventData(Guid.NewGuid().ToString("N"), type,
                    new("agent", s.AgentId), DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(payload), CausationId: s.LeaseId));
        }

        public void PostMessage(CrewScope s, string[]? to, string text) =>
            Append(s, "message.user_posted", new { to = to == null ? (object)"all" : to, text });

        public void UpdateLedger(CrewScope s, string section, string op, string value) =>
            Append(s, "rolecrew.ledger.updated", new { section, op, value });

        public async Task<string> AskOwnerAsync(CrewScope s, string kind, string text, string[] files, CancellationToken ct)
        {
            var id = Guid.NewGuid().ToString("N");
            var reply = new TaskCompletionSource<ApprovalDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
            CancellationToken runStop;
            lock (svc.gate)
            {
                runStop = svc.cancellations.TryGetValue(s.RunId, out var source) ? source.Token : svc.lifetime.Token;
                svc.store.RequestRuntimeApproval(Lease(s), JsonSerializer.SerializeToElement(new { approvalId = id, turnId = s.TurnId,
                    agentId = s.AgentId, previewId = svc.Preview(s.RunId).PreviewId, kind = "every_step", files,
                    detail = (kind == "review" ? "Review requested: " : "Question for you: ") + text,
                    rule = "The agent is waiting for your answer." }));
                svc.pending.Add(id, new(Lease(s), reply));
            }
            try
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, runStop);
                var decision = await reply.Task.WaitAsync(linked.Token);
                string? note;
                lock (svc.gate)
                    note = svc.store.Read(s.RunId).LastOrDefault(e => e.Data.Type == "rolecrew.approval.decided"
                        && e.Data.Payload.GetProperty("approvalId").GetString() == id)?.Data.Payload.GetProperty("note").GetString();
                return JsonSerializer.Serialize(new { decision = decision.ToString().ToLowerInvariant(), note });
            }
            finally { lock (svc.gate) svc.pending.Remove(id); }
        }

        public Task<string> DelegateAsync(CrewScope s, string agentId, string task, CancellationToken ct) =>
            (svc.Delegation ?? throw new InvalidOperationException("Delegation is not set up for this run."))(s, agentId, task, ct);
    }
}
