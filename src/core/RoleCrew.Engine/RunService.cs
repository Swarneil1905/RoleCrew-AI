using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RoleCrew.Domain;
using RoleCrew.EventStore;
using RoleCrew.Policy;
using RoleCrew.Runtimes;
using RoleCrew.Workspaces;

namespace RoleCrew.Engine;

public sealed record ModelSelection(string Provider, string Model, string Endpoint, int MaxOutputTokens);

// Host owns profile exclusivity; each dispatch has one supervised, cancellable task.
public sealed partial class RunService : IDisposable
{
    private readonly SqliteEventStore store;
    public ArtifactStore Artifacts { get; }
    public string ReadArtifact(string hash) => Artifacts.Read(hash);
    private readonly DispatchPolicy policy;
    private CrewLibrary? budgetLibrary;
    private readonly Func<ModelSelection, IAgentRuntime> runtimeFactory;
    private readonly IConnectionDirectory directory;
    private readonly CancellationTokenSource lifetime = new();
    private readonly ConcurrentDictionary<string, Task> tasks = new();
    private readonly object gate = new();
    private readonly string worktreeRoot, profileRoot;
    private readonly Dictionary<string, AttemptLease> leases = new();
    private readonly Dictionary<string, CancellationTokenSource> cancellations = new();
    private readonly TimeSpan attemptTtl;
    private readonly TimeProvider clock;
    private readonly Func<string> nextId;
    public LedgerService Ledger { get; }
    public static readonly TimeSpan InterruptDeadline = TimeSpan.FromSeconds(2);

    public RunService(string profilePath, Func<ModelSelection, IAgentRuntime> runtimeFactory, Func<string,string>? redact = null,
        TimeSpan? attemptTtl = null, CrewLibrary? crewLibrary = null, TimeProvider? clock = null, Func<string>? nextId = null,
        IConnectionDirectory? connections = null)
    {
        this.clock = clock ?? TimeProvider.System;
        this.nextId = nextId ?? (() => Guid.NewGuid().ToString("N"));
        store = new(Path.Combine(profilePath, "events.db"), this.clock, nextEventId: this.nextId, redact: redact);
        exportDirectory = Path.Combine(Path.GetFullPath(profilePath), "exports");
        profileRoot = Path.GetFullPath(profilePath);
        worktreeRoot = Path.Combine(profileRoot, "worktrees");
        policy = new(store, this.nextId);
        Artifacts = new(Path.Combine(profilePath, "artifacts"), store);
        Ledger = new(store, this.clock, this.nextId);
        this.runtimeFactory = runtimeFactory;
        directory = connections ?? new LocalConnections();
        budgetLibrary = crewLibrary;
        store.ReadCrewTokenLimit = scope => Volatile.Read(ref budgetLibrary)?.TokenLimit(scope[5..]);
        this.attemptTtl = attemptTtl ?? TimeSpan.FromMinutes(10);
        if (this.attemptTtl <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(attemptTtl));
    }

    public RunView Start(string crewId, string workspace, string goal, long maxTokens = 16000, decimal maxUsd = 0) =>
        Start(crewId, workspace, goal, maxTokens, maxUsd, AutonomyLevel.ApproveKeySteps);

    // Production launch: a crew file name supplies the level. No crew file keeps approve-key-steps.
    public RunView Start(string crewId, string workspace, string goal, long? maxTokens, decimal maxUsd, CrewLibrary? crews, string? crewFile, CancellationToken ct = default) =>
        Start(crewId, workspace, goal, maxTokens, maxUsd, crews, crewFile, null, ct);

    // There is one New run draft. A fresh click replaces an abandoned choice. The handle
    // is never journaled, so replaying runs.start or restarting cannot reuse it.
    private sealed record BudgetIncrease(string Id, RunView Source, long Tokens, decimal Usd);
    private BudgetIncrease? pendingIncrease;

    public string PrepareBudgetIncrease(string runId)
    {
        var source = Get(runId);
        if (source.EndReason != "budget" || source.MaxTokens is not (> 0 and < 9007199254740991L))
            throw new ArgumentException("Choose a run that stopped at its budget.");
        var usd = decimal.Parse(source.BudgetUsd ?? "0", CultureInfo.InvariantCulture);
        var increase = new BudgetIncrease(nextId(), source, Math.Min(9007199254740991L, source.MaxTokens.Value * 2),
            Math.Min(999999999999999999.999999999m, usd * 2));
        lock (gate) pendingIncrease = increase;
        return increase.Id;
    }

    private string ConsumeBudgetIncrease(string id, string? crewFile, string workspace, string goal, long? tokens, decimal usd)
    {
        lock (gate)
        {
            if (pendingIncrease is not { } choice || choice.Id != id || choice.Source.CrewFile != crewFile ||
                choice.Source.Workspace?.Trim() != workspace || choice.Source.Goal.Trim() != goal ||
                choice.Tokens != tokens || choice.Usd != usd)
                throw new ArgumentException("Choose Run again with a larger budget on the stopped run.");
            pendingIncrease = null;
            return choice.Source.RunId;
        }
    }

    public RunView Start(string crewId, string workspace, string goal, long? maxTokens, decimal maxUsd, CrewLibrary? crews, string? crewFile, RunModels? models, CancellationToken ct = default, string? budgetIncreaseId = null)
    {
        var (connection, model) = DefaultModel(crewId, models);
        var crew = crewFile == null ? null : crews?.Load(crewFile, connection, model, models?.Overrides, directory, ct) ?? throw new InvalidOperationException("Crew files are not available.");
        if (crew != null && models?.MaxRounds is { } rounds) crew = crew with { MaxRounds = rounds };
        if (crew != null) Volatile.Write(ref budgetLibrary, crews);
        else if (models?.Overrides is { Count: > 0 }) throw new ArgumentException("Overrides need a crew file.");
        var raiseBudgetFromRunId = budgetIncreaseId == null ? null
            : ConsumeBudgetIncrease(budgetIncreaseId, crewFile, workspace, goal, maxTokens, maxUsd);
        if (raiseBudgetFromRunId == null && maxTokens > crew?.MaxTokens)
            throw new ArgumentException($"The crew file limits a run to {crew.MaxTokens} tokens. Choose a smaller budget or edit the crew.");
        return Start(crewId, workspace, goal, maxTokens ?? crew?.MaxTokens ?? 16000, maxUsd, crew?.Autonomy ?? AutonomyLevel.ApproveKeySteps, crew, connection, model, models?.ModelApproval, raiseBudgetFromRunId);
    }

    public RunView Start(string crewId, string workspace, string goal, long maxTokens, decimal maxUsd, AutonomyLevel autonomy) =>
        Start(crewId, workspace, goal, maxTokens, maxUsd, autonomy, null, null, null);

    private RunView Start(string crewId, string workspace, string goal, long maxTokens, decimal maxUsd, AutonomyLevel autonomy, CrewLaunch? crew, string? defaultConnection = null, string? defaultModel = null, string? modelApproval = null, string? raiseBudgetFromRunId = null)
    {
        if (modelApproval is not (null or "everyCall" or "cloudOnly" or "never")) throw new ArgumentException("Choose a model approval policy.");
        var (fallbackConnection, fallbackModel) = defaultModel == null ? DefaultModel(crewId, null) : (defaultConnection!, defaultModel);
        if (string.IsNullOrWhiteSpace(workspace) || string.IsNullOrWhiteSpace(goal) || goal.Length > 100000 || maxTokens <= 0 || maxUsd < 0)
            throw new ArgumentException("Workspace, goal and a positive token budget are required.");
        var run = nextId();
        // A missing folder passes so a run can be recorded before the folder exists. QA-10: a plain folder gets a private git copy
        // under the profile, which agents read and writers branch from; the folder itself changes only when the owner accepts.
        var copy = workspace != WorkspaceTools.TextOnly && Directory.Exists(workspace) && WorkspaceTools.For(workspace) == null
            ? PlainFolderCopy.CreateAsync(workspace, Path.Combine(profileRoot, "copies", run)).GetAwaiter().GetResult() : null;
        // A Single agent run is one agent on the goal. With files to work on, it can change them the way a crew's writer does (QA-12).
        var hasFiles = WorkspaceTools.For(copy ?? workspace) != null;
        var lead = crew?.Lead ?? new CrewLaunchMember("assistant", fallbackModel) { Connection = fallbackConnection == "ollama" ? null : fallbackConnection,
            Writes = hasFiles, Instructions = hasFiles ? SingleAgentInstructions : null };
        var target = Target(lead.Connection);
        var workers = crew?.Workers.Select(MemberRecord).ToArray();
        var snapshot = crew == null ? crewId : JsonSerializer.Serialize(crew);
        var crewScope = crew == null ? crewId : "crew:" + crew.Name;
        var created = JsonSerializer.SerializeToNode(new { crewId = crewScope, crewSnapshotHash = Digest(snapshot), goal, workspace, autonomy = AutonomyName(autonomy),
            budgetUsd = maxUsd.ToString(CultureInfo.InvariantCulture), crewFile = crew?.Name, maxTokens, maxRounds = crew?.MaxRounds, completionAgent = crew?.CompletionAgent, speakerSelection = crew?.SpeakerSelection, lead = MemberRecord(lead), workers })!.AsObject();
        if (modelApproval != null) created["modelApproval"] = modelApproval;
        if (raiseBudgetFromRunId != null) created["raiseBudgetFromRunId"] = raiseBudgetFromRunId;
        if (copy != null) created["plainCopy"] = copy; // Only plain-folder runs carry it, so recorded repository runs stay byte-identical.
        Write(run, "run.created", created);
        var recorded = store.Read(run)[0].Data.Payload;
        var instructions = recorded.GetProperty("lead").GetProperty("instructions").GetString();
        goal = recorded.GetProperty("goal").GetString()!; // Use the committed, redacted text for both preview and dispatch.
        Write(run, "message.user_posted", new { to = new[] { lead.AgentId }, text = goal }, new("user", "owner"));
        var huddle = crew?.SpeakerSelection;
        if (huddle != null) goal = HuddlePacket(lead.AgentId, goal, huddle, crew!.Workers.Select(w => w.AgentId), crew.CompletionAgent);
        try
        {
            var crewLimit = crew == null ? maxTokens : crew.MaxTokens ?? Math.Max(16000, maxTokens);
            var preview = policy.Prepare(new DispatchRequest(run, crewScope, lead.AgentId, target.Provider, lead.Model, target.Endpoint, CrewLaunchMember.Packet(goal, instructions),
                4096, 0, 0, new(maxUsd, maxTokens), new(maxUsd, Math.Max(crewLimit, maxTokens)))
                {
                    RaisedFromCrewLimit = maxTokens > crewLimit ? crewLimit : null,
                    ToolSchemaBytes = (crew != null && UsesCrewTools(run) ? CrewSchemaBytes(crew.Workers.Select(w => w.AgentId).ToArray()) : 0) + WorkspaceSchemaBytes(copy ?? workspace)
                });
            lock (gate)
            {
                if (huddle != null && store.HuddleBudgetStop(preview) is { } stop)
                {
                    store.Transition(run, "planned", "cancelled", stop, end: "budget");
                    return Get(run);
                }
                var approval = DispatchApproval(preview, workspace);
                store.PublishDispatch(run, PreviewPayload(preview), approval, "planned", huddle == null ? null :
                    SpeakerChoice(lead.AgentId, huddle, "The crew's main agent opens the huddle."));
                ApplyModelPolicy(preview, approval, allowSaved: true);
            }
        }
        catch
        {
            if (store.RunState(run) == "planned") store.Transition(run, "planned", "failed", "The run failed before the crew could start. Open Inspector for details.");
            throw;
        }
        return Get(run);
    }

    // A member's record omits connection for the seeded Ollama connection, so existing run records and hashes stay byte for byte the same.
    internal const string SingleAgentInstructions = "Work on the goal in the workspace. Use list_files, search and read_file to find what you need " +
        "before you change anything. To change a file, call propose_write with its complete new content; the owner reviews the diff before " +
        "anything is written. Then say in a few sentences what you changed and why, and what you could not check.";

    private static Dictionary<string, object?> MemberRecord(CrewLaunchMember m)
    {
        var record = new Dictionary<string, object?> { ["agentId"] = m.AgentId, ["model"] = m.Model, ["instructions"] = m.Instructions, ["writes"] = m.Writes };
        if (m.Connection != null) record["connection"] = m.Connection;
        return record;
    }

    private ConnectionTarget Target(string? connection) => directory.Find(connection ?? "ollama")
        ?? throw new ArgumentException($"Connection '{connection}' is not set up. Add it in Models, or choose another connection.");

    // The run's default model: explicit connectionId and model, else the one-release shim crewId = "<connection>:<model>".
    private (string Connection, string Model) DefaultModel(string crewId, RunModels? models)
    {
        var (connection, model) = (models?.ConnectionId, models?.Model);
        if (connection == null && model == null)
        {
            var cut = crewId.IndexOf(':');
            if (cut > 0 && directory.Ids.Contains(crewId[..cut])) (connection, model) = (crewId[..cut], crewId[(cut + 1)..]);
        }
        if (connection == null || model == null || !ModelName.IsMatch(model))
            throw new ArgumentException("Choose a connection and model for a budgeted dispatch, for example connection ollama with model llama3.2.");
        Target(connection);
        return (connection, model);
    }

    public IReadOnlyDictionary<string, string> CrewWorkers(string run)
    {
        var created = store.RunCreated(run);
        return created.TryGetProperty("workers", out var workers) && workers.ValueKind == JsonValueKind.Array
            ? workers.EnumerateArray().ToDictionary(w => w.GetProperty("agentId").GetString()!, w => w.GetProperty("model").GetString()!, StringComparer.Ordinal)
            : new Dictionary<string, string>();
    }
    public bool UsesCrewTools(string run) => HuddleStrategy(store.RunCreated(run)) == null && CrewWorkers(run).Count > 0;
    public RunView Get(string run) => View(store.RunSummary(run));
    public IReadOnlyList<RunView> List() => store.RunSummaries().Select(View).ToArray();
    public DispatchPreview Preview(string id)
    {
        var events = store.Read(id);
        // A handoff packet is not the run's own preview: resume and recovery must use the main one.
        var handoffs = HandoffPreviewIds(events);
        var preview = events.LastOrDefault(e => e.Data.Type == "rolecrew.dispatch.previewed" &&
            !handoffs.Contains(e.Data.Payload.GetProperty("previewId").GetString()!));
        return policy.GetPreview(preview?.Data.Payload.GetProperty("previewId").GetString() ?? id);
    }

    public JsonElement PreviewJson(string id) => PreviewPayload(Preview(id));

    public void Approve(string previewId, string consentScope) => Decide(previewId, "approve", null, consentScope, null);

    // Production also requires the provider catalog to confirm a local model. Unknown destinations ask.
    public Func<string, string, bool>? ConfirmLocalModel { private get; init; }

    private bool AllowsModel(DispatchPreview preview)
    {
        var p = preview.Request;
        var mode = ModelConsent.Read(store.RunCreated(p.RunId));
        return ModelConsent.Allows(mode, p.Provider, p.Endpoint, p.Model) &&
            (mode == "never" || ConfirmLocalModel == null || ConfirmLocalModel(p.Endpoint, p.Model));
    }

    private void ApplyModelPolicy(DispatchPreview preview, JsonElement approval, bool allowSaved = false)
    {
        var p = preview.Request;
        var mode = ModelConsent.Read(store.RunCreated(p.RunId));
        if (AllowsModel(preview))
            Launch(preview, preview.ConsentScope, approval, null, automatic: true);
        else if (allowSaved && mode != "everyCall" && approval.GetProperty("savableRuleId").GetString() is { } rule && store.HasCrewRule(rule))
            Launch(preview, preview.ConsentScope, approval, rule, automatic: true);
    }

    private void Launch(DispatchPreview preview, string consentScope, JsonElement approval, string? rule, bool automatic, string? note = null)
    {
        var run = preview.Request.RunId;
        if (HandoffPreviewIds(store.Read(run)).Contains(preview.PreviewId))
            throw new InvalidOperationException("A handoff packet runs only inside its lead's attempt.");
        try { preview = store.ApproveDispatch(preview.PreviewId, consentScope, approval, rule, automatic, note); }
        catch (DispatchBudgetExceededException ex)
        {
            // Another call in this run or a lower crew file limit can make a pending preview unaffordable.
            store.Transition(run, store.RunState(run), "cancelled", ex.Message, end: "budget");
            return;
        }
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        cancellations[run] = cancellation;
        var execution = Task.Run(() => ExecuteAsync(preview, cancellation.Token));
        tasks[run] = execution;
        _ = ExpireAsync(run, cancellation, execution);
    }

    public void Reject(string previewId) => Decide(previewId, "reject", null, null, null);

    public Task WaitAsync(string run) => tasks.TryGetValue(run, out var task) ? task : Task.CompletedTask;
    public Task<RunView> PauseAsync(string run) => InterruptAsync(run, false);
    public RunView Accept(string run)
    {
        var copy = PlainCopy(run);
        var folder = Workspace(run);
        store.Accept(run, (stop, changes) =>
        {
            if (copy != null) return CopyBack(run, copy, folder, changes, stop);
            var branches = changes.Select(change => change.Branch).OfType<string>().Distinct().ToArray();
            var message = stop == null ? "You accepted the result." : $"{KeptText(changes.Count)} {stop}";
            return branches.Length switch
            {
                0 => message,
                1 => $"{message} Changes stay on branch {branches[0]}.",
                _ => $"{message} Changes stay on branches {string.Join(", ", branches)}."
            };
        });
        return Get(run);
    }

    private static string KeptText(int count) => count == 1 ? "You kept 1 change." : $"You kept {count} changes.";

    private string CopyBack(string run, string copy, string folder, IReadOnlyList<AppliedChange> changes, string? stop)
    {
        var approved = changes.Where(c => c.Branch != null).Select(c => (c.Branch!, c.Path)).ToHashSet();
        var result = PlainFolderCopy.ApplyAsync(folder, copy, $"rolecrew/{run}/", Path.Combine(profileRoot, "backups", run),
            approved: approved).GetAwaiter().GetResult();
        return AcceptedText(result, folder, stop);
    }

    public static string AcceptedText(PlainFolderCopy.ApplyResult result, string folder, string? stop = null)
    {
        var text = new StringBuilder(stop == null ? "You accepted the result." :
            result.Copied.Count > 0 ? $"{KeptText(result.Copied.Count)} {stop}" : $"No files were copied into {folder}. {stop}");
        if (stop == null && result.Copied.Count == 0 && result.Skipped.Count == 0) return text.Append(" The crew changed no files.").ToString();
        if (result.Copied.Count > 0)
        {
            text.Append($" Copied {Files(result.Copied.Count)} into {folder}.");
            if (Directory.Exists(result.BackupFolder)) text.Append($" The files they replaced are saved in {result.BackupFolder}.");
        }
        if (result.Skipped.Count > 0)
            text.Append($" Skipped {string.Join(", ", result.Skipped)}. Check for edits in the folder, conflicting changes or linked folders.");
        return text.ToString();
        static string Files(int count) => count == 1 ? "1 file" : $"{count} files";
    }

    internal const string StallQuestion = "The crew has made no progress after re-planning. Tell it how to continue, or stop the run.";
    public Task<RunView> StopAsync(string run) => InterruptAsync(run, true);

    private async Task<RunView> InterruptAsync(string run, bool stop)
    {
        Task execution;
        Task cancel;
        RunView result;
        lock (gate)
        {
            store.InterruptRun(run, "owner", stop);
            cancel = cancellations.TryGetValue(run, out var source) ? source.CancelAsync() : Task.CompletedTask;
            execution = WaitAsync(run);
            result = Get(run);
        }
        // Cancellation callbacks and provider cleanup may themselves be unresponsive.
        try { await Task.WhenAll(execution, cancel).WaitAsync(InterruptDeadline); }
        catch (Exception) { /* The durable interrupt remains authoritative if provider cleanup fails. */ }
        return result;
    }

    public RunView Resume(string run)
    {
        lock (gate)
        {
            if (store.RunState(run) != "paused") throw new InvalidOperationException("Only a paused run can resume.");
            if (HuddleStrategy(store.RunCreated(run)) != null && store.RestoreHuddleQuestion(run)) return Get(run);
            var previous = Preview(run);
            var reply = OwnerContinuation(previous);
            var preview = policy.Prepare(reply == null ? previous.Request : previous.Request with { Packet = reply });
            var approval = DispatchApproval(preview, Workspace(run));
            store.PublishDispatch(run, PreviewPayload(preview), approval, "paused");
            ApplyModelPolicy(preview, approval);
            return Get(run);
        }
    }

    private async Task ExpireAsync(string run, CancellationTokenSource source, Task execution)
    {
        try { await execution.WaitAsync(attemptTtl); }
        catch (TimeoutException)
        {
            lock (gate)
            {
                if (cancellations.GetValueOrDefault(run) != source) return;
                try
                {
                    if (store.RunState(run) is "running" or "awaiting_approval") store.ExpireAttempt(run);
                }
                finally { _ = source.CancelAsync(); }
            }
        }
    }

    public void Dispose()
    {
        lock (gate) { store.PauseForShutdown(); _ = lifetime.CancelAsync(); }
        ReleaseWriters();
    }

    // The lead runs one turn per round while its plan has unfinished steps; without a plan it is one turn.
    private async Task ExecuteAsync(DispatchPreview preview, CancellationToken ct)
    {
        if (await ExecuteTurnAsync(preview, ct) is not { } input) return;
        lock (gate)
        {
            var run = preview.Request.RunId;
            if (ct.IsCancellationRequested || store.RunState(run) != "running") return;
            try
            {
                // The changed ledger needs a fresh preview and policy check.
                var next = policy.Prepare(preview.Request with { Packet = input });
                var approval = DispatchApproval(next, Workspace(run));
                store.PublishDispatch(run, PreviewPayload(next), approval, "running");
                ApplyModelPolicy(next, approval);
            }
            catch (Exception)
            {
                store.Transition(run, "running", "failed", "The run failed while preparing the next step. Open Inspector for details.");
                throw;
            }
        }
    }

    // Under the gate, after the lead's turn ended. Returns the next turn's input, or null when the run
    // completed or is waiting for the owner.
    private string? OwnerContinuation(DispatchPreview preview)
    {
        var run = preview.Request.RunId;
        var answers = store.AnswersAfterPreview(run, preview.PreviewId);
        if (answers.Count == 0) return null;
        var instruction = string.Join("\n", answers.Select(answer =>
            string.IsNullOrWhiteSpace(answer) ? "The owner says: continue." : "The owner says: " + answer));
        return WithApprovedDiffs(run, Ledger.Brief(run, instruction));
    }

    private string? EndOfRound(string run)
    {
        // The lead asked the owner mid-turn: an answer that already came becomes the next turn, otherwise wait.
        if (store.RunState(run) == "awaiting_approval") return null;
        if (!Ledger.IsActive(run))
        {
            store.Transition(run, "running", "completed", "Assistant completed its reply.");
            return null;
        }
        var action = Ledger.RecordRound(run, Ledger.Advanced(run), () => JsonSerializer.SerializeToElement(new
        {
            approvalId = nextId(), turnId = (string?)null, agentId = (string?)null, previewId = (string?)null,
            kind = "ask_human", files = Array.Empty<string>(), estUsd = (string?)null,
            detail = StallQuestion,
            rule = "The crew cannot continue without your answer."
        }));
        return action switch
        {
            StallAction.AskHuman => null,
            StallAction.Replan => Ledger.Brief(run, "No step has moved for 3 rounds. Revise the plan, then continue with the next unfinished step."),
            _ => Ledger.Brief(run, "Continue with the next unfinished step.")
        };
    }

    private async Task<string?> ExecuteTurnAsync(DispatchPreview preview, CancellationToken ct)
    {
        string? followUp = null;
        string? toolResults = null;
        PermissionRequested? rejected = null;
        string cancellation = "The run was stopped while a step was running.";
        var request = preview.Request;
        var run = request.RunId;
        AttemptLease? lease = null;
        IAgentRuntime? runtime = null;
        string? message = null;
        bool ended = false;
        string failure = "runtime.protocol";
        try
        {
            lock (gate)
            {
                ct.ThrowIfCancellationRequested();
                lease = store.Acquire(run, nextId(), request.AgentId, preview.PreviewId, attemptTtl, AttemptEffect.ReadOnly);
                if (UsesCrewTools(run)) IssueCrewToken(lease, request.AgentId);
                leases[run] = lease;
                if (Ledger.Read(run).Plan.Count > 0) Ledger.BeginRound(run);
            }
            runtime = runtimeFactory(new(request.Provider, request.Model, request.Endpoint, request.MaxOutputTokens));
            // The writer's worktree and branch exist from its first turn, so the status bar shows the branch before any proposal.
            if (runtime.Kind is RuntimeKind.Http or RuntimeKind.Fake && IsWriter(run, request.AgentId) && WorkspaceTools.For(Repository(run)) != null) await WriterFor(lease, request.AgentId, ct);
            await using var session = await runtime.StartSessionAsync(CrewSession(runtime.Kind, request.AgentId, lease, preview), ct);
            var tools = new TurnTools(lease.TurnId);
            await foreach (var item in session.SendAsync(new(lease.TurnId, request.Packet), ct).WithCancellation(ct))
            {
                if (item is PermissionRequested permission && !ended)
                {
                    if (await HandlePermission(lease, preview, permission, session, ct) == ApprovalDecision.Reject)
                        rejected = permission;
                    continue;
                }
                string? budgetAsk = null;
                lock (gate)
                {
                    ct.ThrowIfCancellationRequested();
                    if (ended) throw new InvalidOperationException("Runtime emitted after turn end.");
                    if (tools.Record(item) is { } tool)
                    {
                        WriteTurn(lease, tool.Type, tool.Payload, request.AgentId);
                        continue;
                    }
                    switch (item)
                    {
                        case ToolResultsReady continuation:
                            toolResults = continuation.NextPacket;
                            break;
                        case TextDelta delta:
                            if (message != delta.MessageId)
                            {
                                if (message != null) WriteTurn(lease, "message.completed", new { turnId = lease.TurnId, messageId = message }, request.AgentId);
                                message = delta.MessageId;
                                WriteTurn(lease, "message.started", new { turnId = lease.TurnId, messageId = message }, request.AgentId);
                            }
                            WriteTurn(lease, "message.delta", new { turnId = lease.TurnId, messageId = message, text = delta.Text }, request.AgentId);
                            break;
                        case FilePatch change:
                            WriteTurn(lease, "rolecrew.workspace.diff_updated", new {
                                proposalId = change.ProposalId == null ? null : lease.TurnId + "/" + change.ProposalId,
                                state = change.State,
                                files = new[] { new { path = change.Path, added = change.Added, removed = change.Removed, patch = change.Patch } },
                                added = change.Added, removed = change.Removed
                            }, request.AgentId);
                            break;
                        case RoleCrew.Runtimes.Usage usage:
                            budgetAsk = RecordRunUsage(lease, preview, usage);
                            break;
                        case TurnEnded { Reason: StopReason.Completed }:
                            ended = true;
                            break;
                        case TurnEnded { Reason: StopReason.Denied }:
                            cancellation = rejected == null ? "The agent couldn’t get permission, so the run stopped." : RejectionDetail(rejected);
                            throw new OperationCanceledException(ct);
                        case TurnEnded { Reason: StopReason.Cancelled }:
                            throw new OperationCanceledException(ct);
                        case TurnEnded { Reason: StopReason.Failed } stopped when ReplyFailure.Issue(request.AgentId, stopped.ErrorCode) is { } issue:
                            if (message != null) WriteTurn(lease, "message.completed", new { turnId = lease.TurnId, messageId = message }, request.AgentId);
                            var retry = policy.PrepareRetry(preview);
                            if (store.HuddleBudgetStop(retry) is { } limit)
                            {
                                store.TryFailReadOnly(lease, stopped.ErrorCode!, replyIssue: issue, budgetStop: limit);
                                return null;
                            }
                            var approval = ReplyFailure.RetryApproval(DispatchApproval(retry, Workspace(run)), issue);
                            // Publish fresh consent, even when the original call was automatic.
                            store.TryFailReadOnly(lease, stopped.ErrorCode!, replyIssue: issue, retry: (PreviewPayload(retry), approval));
                            return null;
                        case TurnEnded stop:
                            failure = stop.ErrorCode ?? "runtime.interrupted";
                            throw new InvalidOperationException("Runtime failed.");
                        default:
                            throw new InvalidOperationException("Only text output is supported by this crew.");
                    }
                }
                if (budgetAsk != null &&
                    (await AskAsync(lease, preview, GateStep.Budget, "budget", budgetAsk, [], gated: true, ct,
                        replyIssue: ReplyFailure.Issue(request.AgentId, (item as RoleCrew.Runtimes.Usage)?.ErrorCode))).Decision == ApprovalDecision.Reject)
                    throw new OperationCanceledException(ct);
            }
            lock (gate)
            {
                ct.ThrowIfCancellationRequested();
                if (!ended) throw new InvalidOperationException("Runtime ended without a terminal event.");
                if (message != null) WriteTurn(lease, "message.completed", new { turnId = lease.TurnId, messageId = message }, request.AgentId);
                var created = store.RunCreated(run);
                if (HuddleStrategy(created) is { } strategy)
                {
                    // QA-13: tool results go back to the member that asked for them before the next speaker is chosen.
                    if (toolResults != null && store.RunState(run) == "running" && ContinuationsThisTurn(run) < MaxHuddleContinuations)
                        ContinueHuddleTurn(lease, preview, toolResults);
                    else AdvanceHuddle(lease, preview, created, strategy);
                    return null;
                }
                store.Complete(lease);
                leases.Remove(run);
                if (store.RunState(run) == "running")
                {
                    followUp = OwnerContinuation(preview);
                    if (followUp == null && toolResults != null) followUp = WithApprovedDiffs(run, toolResults, preview.PreviewId);
                    else if (followUp == null && EndOfRound(run) is { } brief) followUp = WithApprovedDiffs(run, brief);
                }
            }
        }
        catch (Exception error)
        {
            lock (gate)
            {
                if (ct.IsCancellationRequested) return null;
                if (lease != null && store.FenceFailedWriter(lease)) return null;
                var cancelled = error is OperationCanceledException;
                if (lease != null) store.TryFailReadOnly(lease, cancelled ? "run.cancelled" : failure, cancelled);
                if (store.RunState(run) == "running") store.Transition(run, "running", cancelled ? "cancelled" : "failed", cancelled ? cancellation : FailureText(error, failure));
            }
        }
        finally
        {
            lock (gate) { if (leases.GetValueOrDefault(run) == lease) leases.Remove(run); }
            RevokeCrewToken(lease);
            (runtime as IDisposable)?.Dispose();
        }
        return followUp;
    }

    // QA-02: say what stopped the run. A git timeout names the command; a silent model names the wait.
    private static string FailureText(Exception error, string? failure) => error switch
    {
        TimeoutException timeout => timeout.Message + " The run stopped. Check the folder, then run again.",
        _ when failure == "provider.timeout" => "The model sent nothing for too long, so the run stopped. Check that the model is running, or pick a smaller one.",
        _ => "The model call failed. Open Inspector for details."
    };

    // Caller holds the run gate. A complete receipt updates both the reservation and the replayable usage total.
    internal string? RecordRunUsage(AttemptLease lease, DispatchPreview preview, RoleCrew.Runtimes.Usage usage)
    {
        var request = preview.Request;
        decimal? usd = usage.ReportedUsd ?? (request.InputUsdPerMillion == 0 && request.OutputUsdPerMillion == 0 ? 0m : null);
        policy.Settle(preview.PreviewId, usage.TokensIn, usage.TokensOut, usd);
        // A finish reason can arrive without either count. Keep it even if the owner stops at the budget checkpoint.
        var replyIssue = ReplyFailure.Issue(request.AgentId, usage.ErrorCode);
        if (usage.FinishReason != null || replyIssue != null)
            WriteTurn(lease, "rolecrew.model.finished", new { turnId = lease.TurnId, finishReason = usage.FinishReason, replyIssue }, request.AgentId);
        if (usage.TokensIn is not int input || usage.TokensOut is not int output) return null;
        var earlier = store.Read(lease.RunId).Where(e => e.Data.Type == "rolecrew.usage.recorded").Select(e => e.Data.Payload).ToArray();
        var tokensBefore = earlier.Sum(p => p.GetProperty("tokensIn").GetInt64() + p.GetProperty("tokensOut").GetInt64());
        var dollarsBefore = earlier.Sum(p => p.GetProperty("usd").GetString() is string amount ? decimal.Parse(amount, CultureInfo.InvariantCulture) : 0m);
        WriteTurn(lease, "rolecrew.usage.recorded", new { turnId = lease.TurnId, tokensIn = input, tokensOut = output,
            usd = usd?.ToString(CultureInfo.InvariantCulture), priceStatus = usd.HasValue ? "known" : "unknown" }, request.AgentId);
        if (usd.HasValue && AutonomyGate.CrossesHalf(dollarsBefore, dollarsBefore + usd.Value, request.RunBudget.MaxUsd))
            return $"The run has used over half of its {request.RunBudget.MaxUsd.ToString(CultureInfo.InvariantCulture)} USD budget.";
        if (AutonomyGate.CrossesHalf(tokensBefore, (decimal)tokensBefore + input + output, request.RunBudget.MaxTokens))
            return $"The run has used over half of its {request.RunBudget.MaxTokens} token budget.";
        return null;
    }

    private static JsonElement PreviewPayload(DispatchPreview preview)
    {
        var p = preview.Request;
        return JsonSerializer.SerializeToElement(new { previewId = preview.PreviewId, agentId = p.AgentId, provider = p.Provider, model = p.Model,
            packetHash = preview.PacketHash, estTokensIn = preview.EstTokensIn, estTokensOut = preview.EstTokensOut,
            estUsd = preview.EstUsd?.ToString(CultureInfo.InvariantCulture), consent = "Review required", rule = (string?)null,
            packet = p.Packet, endpoint = p.Endpoint, consentScope = preview.ConsentScope });
    }
    private void Write(string run, string type, object payload, EventActor? actor = null) =>
        store.Append(run, store.LastSequence(run), new EventData(nextId(), type, actor ?? new("system", null), clock.GetUtcNow(), JsonSerializer.SerializeToElement(payload)));
    private void WriteTurn(AttemptLease lease, string type, object payload, string agentId = "assistant") =>
        store.AppendTurn(lease, store.LastSequence(lease.RunId), new EventData(nextId(), type, new("agent", agentId), clock.GetUtcNow(), JsonSerializer.SerializeToElement(payload), CausationId: lease.LeaseId));
    private static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
