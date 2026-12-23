using System.Text.Json;
using RoleCrew.Domain;
using RoleCrew.Policy;
using RoleCrew.EventStore;
using RoleCrew.Runtimes;

namespace RoleCrew.Engine;

// Delegation inside a live lead attempt. The Host RPC wiring for the crew MCP delegate tool comes with #38.
public sealed partial class RunService
{
    private sealed class HandoffSlot
    {
        public string? PreviewId;
        public int MaxOutput;
        public TaskCompletionSource<string?> Answer = null!;
        public void Prepare(DispatchPreview preview)
        {
            PreviewId = preview.PreviewId;
            MaxOutput = preview.Request.MaxOutputTokens;
            Answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
    private readonly Dictionary<string, HandoffSlot> handoffs = new();
    private static readonly System.Text.RegularExpressions.Regex ModelName = new(@"^[A-Za-z0-9][A-Za-z0-9._:/-]{0,127}\z",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Retry packets also require a one-time decision. Only a spawn retry belongs to a suspended lead.
    private static HashSet<string> HandoffPreviewIds(IEnumerable<StoredEvent> events) => events
        .Where(e => e.Data.Type == "rolecrew.approval.requested" && e.Data.Payload.TryGetProperty("previewId", out var preview) &&
            e.Data.Payload.TryGetProperty("approvalId", out var approval) && approval.ValueKind == JsonValueKind.String && preview.ValueKind == JsonValueKind.String &&
            approval.GetString() == preview.GetString() &&
            (!e.Data.Payload.TryGetProperty("replyIssue", out _) || e.Data.Payload.GetProperty("kind").GetString() == "spawn") &&
            (!e.Data.Payload.TryGetProperty("savableRuleId", out var rule) || rule.ValueKind == JsonValueKind.Null))
        .Select(e => e.Data.Payload.GetProperty("approvalId").GetString()!).ToHashSet();

    // Starts one handoff from the lead's active read-only attempt. The owner approves the exact final packet
    // (task plus expanded input artifacts) through approvals.decide; only those bytes reach the worker.
    // Crew files bind role IDs to local models at launch.
    public async Task<HandoffResult> DelegateAsync(string run, AttemptLease leadLease, string agentId, string task,
        IReadOnlyList<string> inputs, string artifactKind, CancellationToken ct)
    {
        var turn = leadLease.RunId == run ? store.Snapshot(run).Turns.SingleOrDefault(t => t.LeaseId == leadLease.LeaseId && t.Status == "active") : null;
        if (turn == null) throw new InvalidOperationException("Delegate from the lead's active attempt.");
        if (HuddleStrategy(store.RunCreated(run)) != null) throw new InvalidOperationException("Huddle members speak one at a time.");
        var lead = policy.GetPreview(turn.Preview).Request;
        if (Preview(run).Request.AgentId != lead.AgentId)
            throw new InvalidOperationException("Only the project's lead can delegate work.");
        var workers = CrewWorkers(run);
        string model;
        var target = Target(null);
        if (workers.Count != 0)
        {
            if (!workers.TryGetValue(agentId, out var memberModel))
                throw new ArgumentException("Choose a worker from the configured crew.");
            model = memberModel;
            var worker = store.Read(run)[0].Data.Payload.GetProperty("workers").EnumerateArray()
                .First(w => w.GetProperty("agentId").GetString() == agentId);
            if (worker.TryGetProperty("connection", out var workerConnection)) target = Target(workerConnection.GetString());
            if (worker.TryGetProperty("instructions", out var instructions)) task = CrewLaunchMember.Packet(task, instructions.GetString());
        }
        else if (agentId.StartsWith("ollama:", StringComparison.Ordinal) && ModelName.IsMatch(agentId[7..]))
            model = agentId[7..];
        else throw new ArgumentException("Choose a local worker using ollama:<model>.");
        var selection = new ModelSelection(target.Provider, model, target.Endpoint, 4096);
        var files = FilesFor(run, agentId);
        var destination = lead with { AgentId = agentId, Provider = selection.Provider, Model = selection.Model, Endpoint = selection.Endpoint,
            Packet = "", ToolSchemaBytes = files == null ? 0 : SchemaBytes(WorkspaceTools.Definitions),
            MaxOutputTokens = selection.MaxOutputTokens, InputUsdPerMillion = 0, OutputUsdPerMillion = 0 };
        var slot = new HandoffSlot();
        // Registered before the packet is published so an early owner decision cannot start a separate run.
        lock (gate)
        {
            if (!handoffs.TryAdd(run, slot)) throw new InvalidOperationException("Answer the pending handoff before starting another.");
        }
        try
        {
            await using var session = new LazySession(agentId, files,
                () => runtimeFactory(selection with { MaxOutputTokens = slot.MaxOutput }));
            var round = new DelegationRound(store, clock, nextId, Artifacts, policy,
                (_, token) => slot.Answer.Task.WaitAsync(token), // The worker runs under the output cap its approved reservation was sized for.
                preview => { lock (gate) slot.Prepare(preview); },
                async (workerLease, preview, usage, token) =>
                {
                    string? detail;
                    lock (gate) detail = RecordRunUsage(workerLease, preview, usage);
                    if (detail != null && (await AskAsync(workerLease, preview, GateStep.Budget, "budget", detail, [], true, token,
                        replyIssue: ReplyFailure.Issue(agentId, usage.ErrorCode))).Decision == ApprovalDecision.Reject)
                    {
                        lock (gate)
                        {
                            if (store.RunState(run) == "running") store.InterruptRun(run, "owner", true);
                            if (cancellations.TryGetValue(run, out var active)) _ = active.CancelAsync();
                        }
                        throw new OperationCanceledException("The owner stopped the worker at its budget checkpoint.", token);
                    }
                }, AllowsModel);
            var worker = new ReadOnlyWorker(agentId, session, destination) { ReviewContext = WithApprovedDiffs(run, "") };
            return await round.HandoffAsync(leadLease, turn.Agent, worker, nextId(),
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
    private sealed class LazySession(string agentId, WorkspaceTools? files, Func<IAgentRuntime> create) : IAgentSession
    {
        private IAgentSession? session;
        public async IAsyncEnumerable<RuntimeEvent> SendAsync(TurnInput input, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            // Each approved packet includes its own history and gets its own output cap.
            var runtime = create();
            using var owner = runtime as IDisposable;
            var start = new SessionStart(agentId);
            if (files != null && runtime.Kind == RuntimeKind.Http)
                start = start with { Tools = WorkspaceTools.Definitions, Invoke = async (name, args, token) => new(await files.InvokeAsync(name, args, token)) };
            await using var active = await runtime.StartSessionAsync(start, ct);
            session = active;
            try
            {
                await foreach (var item in active.SendAsync(input, ct).WithCancellation(ct)) yield return item;
            }
            finally { session = null; }
        }
        public Task RespondAsync(string requestId, ApprovalDecision decision, CancellationToken ct) =>
            session == null ? Task.CompletedTask : session.RespondAsync(requestId, decision, ct);
        public Task CancelAsync(CancellationToken ct) => session == null ? Task.CompletedTask : session.CancelAsync(ct);
        public ValueTask DisposeAsync() => session?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}
