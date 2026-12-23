using System.Collections.Concurrent;
using System.Text.Json;
using RoleCrew.CrewMcp;
using RoleCrew.Domain;
using RoleCrew.EventStore;
using RoleCrew.Runtimes;

namespace RoleCrew.Engine;

// Where a CLI agent reaches the crew tools: the shim to start and the pipe the core listens on.
public sealed record CrewMcpEndpoint(string PipeName, string ShimCommand, IReadOnlyList<string> Arguments);

// Crew MCP tools write the same wire events the engine does, as the agent that holds the live turn.
public sealed partial class RunService
{
    private sealed record CrewGrant(string Token, string LeaseId);
    private readonly ConcurrentDictionary<string, CrewGrant> crewTokens = new();
    private CrewMcpServer? crewServer;

    // Fields cannot capture this, so initialise once under the runtime's own guard.
    public CrewMcpServer Crew => LazyInitializer.EnsureInitialized(ref crewServer, () => new(new CrewHost(this)));

    // Set by the host once the crew pipe is listening. Without it CLI agents get no crew tools.
    public CrewMcpEndpoint? CrewEndpoint { get; private set; }

    public Task ServeCrewTools(CrewMcpEndpoint endpoint, CancellationToken ct)
    {
        var serving = CrewMcpPipe.ServeAsync(Crew, endpoint.PipeName, ct);
        CrewEndpoint = endpoint;
        return serving;
    }

    // The token for the run's live turn, to hand to the agent's MCP shim. Null when no turn is active.
    public string? CrewToken(string run) => crewTokens.GetValueOrDefault(run)?.Token;

    private void IssueCrewToken(AttemptLease lease, string agentId) =>
        crewTokens[lease.RunId] = new(Crew.Issue(new(lease.RunId, agentId, lease.TurnId, lease.LeaseId)
            { Workers = CrewWorkers(lease.RunId).Keys.ToArray() }), lease.LeaseId);

    private static int SchemaBytes(IEnumerable<ToolDefinition> tools) =>
        tools.Sum(t => System.Text.Encoding.UTF8.GetByteCount(t.InputSchema.GetRawText()) + 64);

    private static int WorkspaceSchemaBytes(string workspace) => WorkspaceTools.For(workspace) == null ? 0 :
        SchemaBytes(WorkspaceTools.Definitions.Append(WorkspaceTools.ProposeWrite));

    private static int CrewSchemaBytes(string[] workers)
    {
        var definitions = CrewMcpServer.ToolList(workers);
        return System.Text.Encoding.UTF8.GetByteCount(definitions.ToJsonString()) + 64 * definitions.Count;
    }

    // Only the turn that issued the grant may remove it; a relaunch's newer grant survives.
    private void RevokeCrewToken(AttemptLease? lease)
    {
        if (lease != null && crewTokens.GetValueOrDefault(lease.RunId) is { } grant && grant.LeaseId == lease.LeaseId
            && crewTokens.TryRemove(new(lease.RunId, grant))) Crew.Revoke(grant.Token);
    }

    // The session start for the live turn: in-process tools for HTTP models, an MCP server for CLI agents.
    private SessionStart CrewSession(RuntimeKind kind, string agentId, AttemptLease lease, DispatchPreview preview)
    {
        var token = CrewToken(lease.RunId);
        // Every HTTP agent, in a huddle or a delegation, can read the run's workspace when it is a git repository. Writers can also propose changes.
        var files = kind == RuntimeKind.Http ? FilesFor(lease.RunId, agentId) : null;
        ToolDefinition[] own = files == null ? [] : IsWriter(lease.RunId, agentId) ? [.. WorkspaceTools.Definitions, WorkspaceTools.ProposeWrite] : [.. WorkspaceTools.Definitions];
        async Task<ToolResult> Own(string name, JsonElement args, CancellationToken ct)
        {
            if (name != "propose_write") return new(await files!.InvokeAsync(name, args, ct));
            var result = await ProposeWriteAsync(lease, preview, args, ct);
            files = FilesFor(lease.RunId, agentId);
            return result;
        }
        if (token == null) return own.Length == 0 ? new(agentId) : new(agentId) { Tools = own, Invoke = Own };
        switch (kind)
        {
            case RuntimeKind.Http:
                var tools = CrewMcpServer.ToolList(CrewWorkers(lease.RunId).Keys.ToArray()).Select(t => new ToolDefinition(t!["name"]!.GetValue<string>(),
                    t["description"]!.GetValue<string>(), JsonSerializer.SerializeToElement(t["inputSchema"]))).ToArray();
                return new(agentId) { Tools = [.. tools, .. own],
                    Invoke = async (name, args, ct) => own.Any(t => t.Name == name)
                        ? await Own(name, args, ct) : new(await Crew.InvokeAsync(token, name, args, ct)) };
            case RuntimeKind.Acp or RuntimeKind.CodexAppServer when CrewEndpoint is { } endpoint:
                return new(agentId) { Mcp = new("rolecrew-crew", endpoint.ShimCommand, endpoint.Arguments, new Dictionary<string, string> {
                    ["ROLECREW_MCP_PIPE"] = endpoint.PipeName, ["ROLECREW_MCP_TOKEN"] = token }) };
            default: return new(agentId);
        }
    }

    private sealed class CrewHost(RunService svc) : ICrewToolHost
    {
        private static AttemptLease Lease(CrewScope s) => new(s.RunId, s.TurnId, s.LeaseId);

        private void Append(CrewScope s, string type, object payload)
        {
            lock (svc.gate)
                svc.store.AppendTurn(Lease(s), svc.store.LastSequence(s.RunId), new EventData(svc.nextId(), type,
                    new("agent", s.AgentId), svc.clock.GetUtcNow(), JsonSerializer.SerializeToElement(payload), CausationId: s.LeaseId));
        }

        // The event's actor is the agent; the thread shows that name, not "You".
        public void PostMessage(CrewScope s, string[]? to, string text)
        {
            if (to?.Any(agent => agent != s.AgentId && agent != "owner" && !s.Workers.Contains(agent)) == true)
                throw new FormatException("Choose a recipient from this crew.");
            Append(s, "message.user_posted", new { to = to == null ? (object)"all" : to, text });
        }

        public void UpdateLedger(CrewScope s, string section, string op, string value)
        {
            lock (svc.gate)
            {
                var snapshot = svc.store.Snapshot(s.RunId);
                if (snapshot.State != "running" || snapshot.Turns.All(t => t.LeaseId != s.LeaseId || t.Status != "active" || t.Expires <= svc.clock.GetUtcNow()))
                    throw new InvalidOperationException("This crew tool session is no longer active.");
                try { svc.Ledger.ApplyUpdate(s.RunId, section, op, value, Lease(s), s.AgentId); }
                catch (LedgerValidationException error) { throw new FormatException(error.Message); }
            }
        }

        // Journaled like a stalled-crew question, so a restart or a dropped shim cannot lose it. The owner answers
        // through approvals.decide; the answer starts the lead's next turn (or joins the turn still running).
        public string AskOwner(CrewScope s, string kind, string text, string[] files)
        {
            lock (svc.gate)
            {
                svc.store.RequestRuntimeApproval(Lease(s), JsonSerializer.SerializeToElement(new { approvalId = svc.nextId(),
                    turnId = (string?)null, agentId = s.AgentId, previewId = (string?)null, kind = "ask_human", files, estUsd = (string?)null,
                    detail = (kind == "review" ? "Review requested: " : "Question for you: ") + text,
                    rule = "The agent is waiting for your answer." }));
            }
            return "Sent to the owner. Finish your turn now; the answer arrives as your next instruction.";
        }

        public async Task<string> DelegateAsync(CrewScope s, string agentId, string task, string[] inputs, string artifactKind, CancellationToken ct)
        {
            try
            {
                var result = await svc.DelegateAsync(s.RunId, Lease(s), agentId, task, inputs, artifactKind, ct);
                return JsonSerializer.Serialize(new { handoffId = result.HandoffId, artifactId = result.ArtifactId, reply = result.Reply });
            }
            catch (ArgumentException error) { throw new FormatException(error.Message); }
        }
    }
}
