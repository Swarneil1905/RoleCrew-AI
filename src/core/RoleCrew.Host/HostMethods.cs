using System.Globalization;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Protocol;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Host;

public sealed class HostMethods(CancellationTokenSource stop, ProfileCredentials credentials, RunService runs) : RpcServerStub
{
    public AgentLibrary Agents { get; init; } = new(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.CurrentDirectory);
    public override Task<AgentList> AgentsListAsync(Empty p, CancellationToken ct) => Task.FromResult(new AgentList { Agents = Agents.List(ct).Select(x => new AgentFile { AgentId = x.AgentId, Markdown = x.Markdown, Scope = x.Scope }).ToArray() });
    public override Task<AgentFile> AgentsGetAsync(AgentKey p, CancellationToken ct)
    {
        var agent = Agents.Get(p.AgentId, ct);
        return Task.FromResult(new AgentFile { AgentId = agent.AgentId, Markdown = agent.Markdown, Scope = agent.Scope });
    }
    public override Task<AgentKey> AgentsSaveAsync(AgentFile p, CancellationToken ct)
    {
        Agents.Save(p.AgentId, p.Markdown, ct, p.CreateOnly == true);
        return Task.FromResult(new AgentKey { AgentId = p.AgentId });
    }
    public override Task<ValidationResult> AgentsValidateAsync(AgentFile p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new ValidationResult { Errors = Agents.Validate(p.AgentId, p.Markdown).Select(x => new ValidationError { Path = x.Path, Line = x.Line, Message = x.Message, Fix = x.Fix }).ToArray() });
    }
    public CrewLibrary Crews { get; init; } = new(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.CurrentDirectory);
    public override Task<CrewList> CrewsListAsync(Empty p, CancellationToken ct) => Task.FromResult(new CrewList { Crews = Crews.List(ct).Select(x => new CrewFile { CrewId = x.CrewId, Yaml = x.Yaml }).ToArray() });
    public override Task<CrewFile> CrewsGetAsync(CrewKey p, CancellationToken ct) { var crew = Crews.Get(p.CrewId, ct); return Task.FromResult(new CrewFile { CrewId = crew.CrewId, Yaml = crew.Yaml }); }
    public override Task<CrewKey> CrewsSaveAsync(CrewFile p, CancellationToken ct) { Crews.Save(p.CrewId, p.Yaml, ct, p.CreateOnly == true, p.ExpectedYaml); return Task.FromResult(new CrewKey { CrewId = p.CrewId }); }
    public override Task<ValidationResult> CrewsValidateAsync(CrewFile p, CancellationToken ct) =>
        Task.FromResult(new ValidationResult { Errors = Crews.Validate(p.CrewId, p.Yaml, ct).Select(x => new ValidationError { Path = x.Path, Line = x.Line, Message = x.Message, Fix = x.Fix }).ToArray() });
    public override Task<CrewCatalog> CrewsCatalogAsync(Empty p, CancellationToken ct)
    {
        var agents = Agents.List(ct);
        return Task.FromResult(new CrewCatalog { AgentIds = agents.Select(agent => agent.AgentId).ToArray(),
            AgentModels = agents.Select(agent => new AgentModel { AgentId = agent.AgentId, Model = Agents.ModelOf(agent) }).ToArray(),
            CrewIds = Crews.List(ct).Select(crew => crew.CrewId).ToArray() });
    }
    public override async Task<CrewTestResult> CrewsTestAsync(CrewFile p, CancellationToken ct)
    {
        var members = Crews.RehearsalMembers(p.CrewId, p.Yaml, ct);
        const string script = "turns: [[{text: Ready}]]";
        var runtime = new Runtimes.Fake.FakeRuntime(members.ToDictionary(id => id, _ => script), TimeProvider.System, () => Guid.NewGuid().ToString("N"));
        foreach (var id in members)
        {
            await using var session = await runtime.StartSessionAsync(new(id), ct);
            var completed = false;
            await foreach (var item in session.SendAsync(new("rehearsal", "Check crew setup"), ct))
                if (item is Runtimes.TurnEnded ended) completed = ended.Reason == Runtimes.StopReason.Completed;
            ct.ThrowIfCancellationRequested();
            if (!completed) throw new InvalidOperationException($"The fake agent '{id}' could not finish its turn.");
        }
        return new() { Agents = members };
    }
    private static RunSummary Summary(RunView run) => new() { RunId = run.RunId, CrewId = run.CrewId, Goal = run.Goal,
        CrewName = run.CrewName, CreatedAt = run.CreatedAt, UpdatedAt = run.UpdatedAt,
        SpentUsd = run.SpentUsd, BudgetUsd = run.BudgetUsd, StepLabel = run.StepLabel,
        PendingApprovals = run.PendingApprovals, WorktreeBranch = run.WorktreeBranch,
        AppliedChanges = run.AppliedChanges, AppliedBranches = run.AppliedBranches, PlainFolder = run.PlainFolder,
        ReplyIssue = run.ReplyIssue,
        EndReason = run.EndReason == null ? null : JsonSerializer.Deserialize<RunEndReason>(JsonSerializer.Serialize(run.EndReason), ProtocolWire.Options), EndDetail = run.EndDetail, Workspace = run.Workspace, CrewFile = run.CrewFile, MaxRounds = run.MaxRounds, MaxTokens = run.MaxTokens,
        Agents = run.Agents.Select(a => new RunAgentSummary { AgentId = a.AgentId, Name = a.Name, Runtime = a.Runtime,
            Kind = a.Kind, State = a.State, Writes = a.Writes, Model = a.Model }).ToArray(),
        State = JsonSerializer.Deserialize<RunState>(JsonSerializer.Serialize(run.State), ProtocolWire.Options), LastSeq = run.LastSeq };
    public override Task<BudgetIncrease> RunsPrepareBudgetIncreaseAsync(RunKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new BudgetIncrease { IncreaseId = runs.PrepareBudgetIncrease(p.RunId) });
    }
    public override Task<RunSummary> RunsStartAsync(StartRun p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var maxUsd = p.Budget?.MaxUsd is { } value ? decimal.Parse(value, CultureInfo.InvariantCulture) : 0;
        var models = new RunModels(p.ConnectionId, p.Model, p.Overrides?.Select(o => new ModelOverride(o.AgentId, o.ConnectionId, o.Model)).ToArray(), (int?)p.MaxRounds, p.ModelApproval);
        return Task.FromResult(Summary(runs.Start(p.CrewId, p.WorkspaceId, p.Goal, p.Budget?.MaxTokens, maxUsd, Crews, p.CrewFile, models, ct, p.BudgetIncreaseId)));
    }
    public override async Task<RunSummary> RunsPauseAsync(RunKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Summary(await runs.PauseAsync(p.RunId));
    }
    public override Task<RunSummary> RunsAcceptAsync(RunKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Summary(runs.Accept(p.RunId)));
    }
    public override async Task<RunSummary> RunsStopAsync(RunKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Summary(await runs.StopAsync(p.RunId));
    }
    public override Task<RunSummary> RunsResumeAsync(RunKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Summary(runs.Resume(p.RunId)));
    }
    public override Task<MessageKey> RunsPostMessageAsync(PostMessage p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var to = p.To.ValueKind switch
        {
            JsonValueKind.String when p.To.GetString() == "all" => [],
            JsonValueKind.Array => p.To.EnumerateArray().Select(x => x.GetString() ?? "").ToArray(),
            _ => throw new ArgumentException("Choose all or a list of agents."),
        };
        return Task.FromResult(new MessageKey { MessageId = runs.PostMessage(p.RunId, to, p.Text) });
    }
    public override Task<RunSummary> RunsReconcileAsync(ReconcileRun p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Summary(runs.Reconcile(p.RunId, p.Action switch { ReconcileAction.Resume => "resume",
            ReconcileAction.Stop => "stop", _ => "discard_changes" })));
    }
    public override Task<RunSummary> RunsGetAsync(RunKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Summary(runs.Get(p.RunId)));
    }
    private static readonly JsonSerializerOptions LocalFileJson = new(JsonSerializerDefaults.Web);
    public override async Task<ExportResult> RunsExportAsync(RunExportRequest p, CancellationToken ct)
    {
        var transcript = runs.ReadTranscript(p.RunId, ct);
        if (p.Replay != true)
            return new ExportResult { ArtifactId = runs.SaveLocalExport("transcript", output =>
                JsonSerializer.Serialize(output, transcript, LocalFileJson)) };
        var turns = await InspectorReplay.RunAsync(transcript, runs.RedactInspectorText, ct);
        ct.ThrowIfCancellationRequested();
        var file = runs.SaveLocalExport("replay", output => JsonSerializer.Serialize(output, new {
            runId = transcript.RunId, throughSeq = transcript.LastSeq, runtime = "fake", turns, recordedEvents = transcript.Events }, LocalFileJson));
        return new ExportResult { ArtifactId = file, ReplayedTurns = turns.Count };
    }
    public override Task<RunList> RunsListAsync(Empty p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new RunList { Runs = runs.List().Select(Summary).ToArray() });
    }
    public override Task<DispatchPreviewed> PreviewGetAsync(PreviewKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var preview = runs.PreviewJson(p.PreviewId).Deserialize<DispatchPreviewed>(ProtocolWire.Options)!;
        // Where the model runs and where its price came from are looked up now, not stored in the event, so the record of past previews never changes.
        var facts = Catalog?.Describe(preview.Provider, preview.Model);
        return Task.FromResult(facts is { } f ? preview with { Location = f.Location, PriceSource = f.PriceSource } : preview);
    }
    private static string? Field(JsonElement row, string name) =>
        row.TryGetProperty(name, out var field) ? field.GetString() : null;
    public override Task<ApprovalList> ApprovalsListAsync(ApprovalFilter p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (p.DecidedOffset is long offset)
        {
            var history = runs.DecidedInbox(p.RunId, offset).Select(entry => ToApproval(entry.RunId, entry.Request) with {
                Seq = entry.Seq, RequestedAt = entry.At, SavableRuleId = null,
                Decision = Enum.Parse<RoleCrew.Protocol.ApprovalDecision>(entry.Decision, true),
                DecidedAt = entry.DecidedAt, Note = entry.Note, Automatic = entry.Automatic
            });
            return Task.FromResult(DecisionPage(history, offset));
        }
        var approvals = runs.PendingInbox(p.RunId).Select(entry => ToApproval(entry.RunId, entry.Request) with { Seq = entry.Seq, RequestedAt = entry.At }).ToArray();
        return Task.FromResult(new ApprovalList { Approvals = approvals });
    }
    // Leave room for the RPC envelope. A request and note can each fit separately but exceed one frame together.
    public static ApprovalList DecisionPage(IEnumerable<PendingApproval> history, long offset)
    {
        var page = new List<PendingApproval>();
        var available = PipeFraming.MaxBytes - 4096;
        foreach (var item in history)
        {
            if (page.Count < 20) available -= JsonSerializer.SerializeToUtf8Bytes(item, ProtocolWire.Options).Length + 1;
            if (page.Count == 20 || (available < 0 && page.Count > 0))
                return new ApprovalList { Approvals = page, NextOffset = offset + page.Count };
            page.Add(available >= 0 ? item : new PendingApproval {
                RunId = item.RunId, ApprovalId = item.ApprovalId, Kind = item.Kind, AgentId = item.AgentId,
                Decision = item.Decision, DecidedAt = item.DecidedAt, Automatic = item.Automatic,
                Detail = "This decision is too large to display here. Open the run for details."
            });
        }
        return new ApprovalList { Approvals = page };
    }

    private static PendingApproval ToApproval(string run, JsonElement row) => new() {
        RunId = run, ApprovalId = row.GetProperty("approvalId").GetString()!,
        ReplyIssue = Field(row, "replyIssue"),
        TurnId = Field(row, "turnId"), AgentId = Field(row, "agentId"), PreviewId = Field(row, "previewId"),
        Kind = row.GetProperty("kind").Deserialize<ApprovalKind>(ProtocolWire.Options),
        Detail = row.GetProperty("detail").GetString()!, Rule = Field(row, "rule"), EstUsd = Field(row, "estUsd"),
        Files = row.TryGetProperty("files", out var files) ? files.Deserialize<string[]>() : null,
        SavableRuleId = Field(row, "savableRuleId"), ProposalId = Field(row, "proposalId")
    };

    public override Task<Empty> ApprovalsDecideAsync(DecideApproval p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        runs.Decide(p.ApprovalId, p.Decision.ToString().ToLowerInvariant(), p.Note, p.ConsentScope, p.AlwaysAllowRuleId);
        return Task.FromResult(new Empty());
    }
    public override Task<SpanList> InspectorSpansAsync(TraceRequest p, CancellationToken ct)
    {
        var spans = runs.InspectSpans(p.RunId, ct);
        // Bounded event windows keep ordinary streaming runs below the pipe frame limit.
        var after = p.AfterSeq ?? 0;
        var last = spans.SelectMany(s => s.Events).Max(e => e.Seq);
        var end = Math.Min(last, after + 256);
        bool InPage(long seq) => seq > after && seq <= end;
        return Task.FromResult(new SpanList {
            LocalFile = p.WriteLocalFile == true ? runs.ExportLocalTrace(p.RunId, spans) : null,
            NextSeq = end < last ? end : null,
            Spans = spans.Where(s => InPage(s.StartSeq) || s.Events.Any(e => InPage(e.Seq))).Select(s => new RoleCrew.Protocol.Span { SpanId = s.SpanId, ParentSpanId = s.ParentSpanId,
                Name = s.Name, StartedAt = s.StartedAt, EndedAt = s.EndedAt,
                Attributes = s.Attributes.Select(a => new TraceAttribute { Key = a.Key, Value = a.Value }).ToArray(),
                Events = s.Events.Where(e => InPage(e.Seq)).Select(e => new TraceEvent { Seq = e.Seq, Type = e.Type, At = e.At }).ToArray()
            }).ToArray()
        });
    }
    public override Task<RedactedBlob> InspectorBlobAsync(BlobKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var content = (p.Hash, p.PreviewId) switch {
            ({ } hash, null) => runs.ReadArtifact(hash),
            (null, { } preview) => runs.ReadInspectorPacket(preview),
            _ => throw new ArgumentException("Choose an artifact or a preview packet.")
        };
        return Task.FromResult(new RedactedBlob { Content = content });
    }
    // Left null by embedders that do not serve connections (most contract tests); the stub then reports the method as unsupported.
    public ConnectionService? Connections { get; init; }
    public ModelCatalog? Catalog { get; init; }
    public ProfileConnections? Profile { get; init; }
    public OllamaService? Ollama { get; init; }
    public override async Task<Empty> OllamaPullAsync(OllamaModel p, CancellationToken ct)
    {
        await (Ollama ?? throw new NotSupportedException()).PullAsync(p.Model, ct);
        lastOllama = null; // the kept list no longer matches what is installed
        return new Empty();
    }
    public override Task<Empty> OllamaCancelPullAsync(OllamaModel p, CancellationToken ct)
    {
        (Ollama ?? throw new NotSupportedException()).CancelPull(p.Model);
        return Task.FromResult(new Empty());
    }
    public override async Task<Empty> OllamaRemoveAsync(OllamaModel p, CancellationToken ct)
    {
        await (Ollama ?? throw new NotSupportedException()).RemoveAsync(p.Model, ct);
        lastOllama = null;
        return new Empty();
    }
    public override Task<ModelList> ModelsListAsync(ModelsQuery p, CancellationToken ct) =>
        (Catalog ?? throw new NotSupportedException()).ListAsync(p.ConnectionId, p.Refresh == true, ct);
    public override Task<Empty> ModelsSetEnabledAsync(SetModelEnabled p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        (Profile ?? throw new NotSupportedException()).SetEnabled(p.ConnectionId, p.ModelId, p.Enabled);
        return Task.FromResult(new Empty());
    }
    public override Task<Empty> PricesSetAsync(SetPrice p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        (Profile ?? throw new NotSupportedException()).SetPrice(p.ConnectionId, p.ModelId, p.InputPerMillion, p.OutputPerMillion);
        return Task.FromResult(new Empty());
    }
    public WorkspaceService Workspaces { get; init; } = new();
    public HttpClient SetupHttp { get; init; } = new(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(3) });
    private ConnectionService Service => Connections ?? throw new NotSupportedException();
    public override Task<ConnectionList> ConnectionsListAsync(Empty p, CancellationToken ct) { ct.ThrowIfCancellationRequested(); return Task.FromResult(Service.List()); }
    public override Task<ConnectionSummary> ConnectionsAddAsync(AddConnection p, CancellationToken ct) { ct.ThrowIfCancellationRequested(); return Task.FromResult(Service.Add(p)); }
    public override Task<ConnectionTest> ConnectionsTestAsync(ConnectionKey p, CancellationToken ct) => Service.TestAsync(p.ConnectionId, ct);
    public override Task<Empty> ConnectionsRemoveAsync(ConnectionKey p, CancellationToken ct) { ct.ThrowIfCancellationRequested(); Service.Remove(p.ConnectionId); return Task.FromResult(new Empty()); }
    // The screens that wait on a slow check show the last result first. Only this core's memory holds it; a new core has none until a check runs.
#if ROLECREW_DEV_FIXTURES
    internal SetupChecks? FixtureChecks { get; init; }
#endif
    private SetupChecks? lastChecks;
    private OllamaStatus? lastOllama;
    // Stamped when the check starts, so a slow older check never replaces a newer one.
    private static readonly object cacheLock = new();
    private static T Keep<T>(ref T? slot, T fresh, Func<T, string?> at) where T : class
    {
        lock (cacheLock) { if (slot == null || string.CompareOrdinal(at(fresh), at(slot)) >= 0) slot = fresh; }
        return fresh;
    }
    private static string Now() => DateTimeOffset.UtcNow.ToString("O");
    public override async Task<SetupChecks> SystemChecksAsync(Empty p, CancellationToken ct)
    {
        var started = Now();
#if ROLECREW_DEV_FIXTURES
        if (FixtureChecks != null) return Keep(ref lastChecks, FixtureChecks with { CheckedAt = started }, c => c.CheckedAt);
#endif
        return Keep(ref lastChecks, (await SetupProbe.RunAsync(RoleCrew.Runtimes.Model.ModelProviders.All[0].Endpoint, SetupHttp, ct)) with { CheckedAt = started }, c => c.CheckedAt);
    }
    public override Task<SetupChecks> SystemLastChecksAsync(Empty p, CancellationToken ct) => Task.FromResult(lastChecks ?? new SetupChecks { Checks = [] });
    public override async Task<OllamaStatus> OllamaListAsync(Empty p, CancellationToken ct)
    {
        var started = Now();
        return Keep(ref lastOllama, (await (Ollama ?? throw new NotSupportedException()).ListAsync(ct)) with { CheckedAt = started }, s => s.CheckedAt);
    }
    public override Task<OllamaStatus> OllamaLastAsync(Empty p, CancellationToken ct) =>
        Task.FromResult(lastOllama ?? new OllamaStatus { Running = false, Version = null, Endpoint = "", Message = "", Models = [] });
    public override Task<WorkspaceStatus> WorkspacesOpenAsync(OpenWorkspace p, CancellationToken ct) => Workspaces.OpenAsync(p.Path, ct);
    public override Task<WorkspaceStatus> WorkspacesStatusAsync(WorkspaceKey p, CancellationToken ct) => Workspaces.StatusAsync(p.WorkspaceId, ct);
    public override Task<Empty> ConnectionsSetKeyAsync(SetConnectionKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Service.SetKey(p.ConnectionId, p.Key);
        return Task.FromResult(new Empty());
    }
    public override Task<Empty> SystemShutdownAsync(Empty p, CancellationToken ct)
    {
        stop.CancelAfter(100);
        return Task.FromResult(new Empty());
    }
}
