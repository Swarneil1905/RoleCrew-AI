using RoleCrew.Host;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Protocol;
using System.Runtime.CompilerServices;
using System.Text.Json;
using (var subscription = new CancellationTokenSource())
using (var stream = new CancelAfterHeaderStream(subscription))
using (var gate = new SemaphoreSlim(1))
{
    await PipeFraming.WriteAsync(stream, new { text = "complete frame" }, gate, default, subscription.Token);
    stream.Position = 0;
    var frame = await PipeFraming.ReadAsync(stream, default);
    if (frame?.GetProperty("text").GetString() != "complete frame") throw new Exception("Cancelled subscription truncated a frame.");
}
// Replay a pre-stage request and round-trip the additive wire metadata without rewriting the journal.
var oldEvent = JsonSerializer.SerializeToElement(new {
    eventId = "e", runId = "r", seq = 1, type = "rolecrew.approval.requested", version = 1,
    actor = new { kind = "system" }, at = DateTimeOffset.UtcNow,
    payload = new { approvalId = "a", agentId = "author", kind = "write", detail = "Edit", rule = (string?)null }
});
var stage = new StageProjection();
var link = stage.Append(oldEvent.GetProperty("type").GetString()!, oldEvent.GetProperty("payload"));
var replay = oldEvent.Deserialize<WireEvent>(ProtocolWire.Options)! with {
    Stage = JsonSerializer.SerializeToElement(link).Deserialize<StageLink>(ProtocolWire.Options)
};
var roundTrip = JsonSerializer.SerializeToElement<WireEvent>(replay, ProtocolWire.Options).Deserialize<WireEvent>(ProtocolWire.Options)!;
if (roundTrip.Stage is not { FromAgent: "author", ToAgent: "you", State: "waiting", Label: "Edit" } || oldEvent.TryGetProperty("stage", out _))
    throw new Exception("Stage metadata failed to replay or round-trip.");

if (stage.Append("turn.started", JsonSerializer.SerializeToElement(new { turnId = "t", agentId = "author" }))?.state != "working" ||
    stage.Append("turn.completed", JsonSerializer.SerializeToElement(new { turnId = "t", stopReason = "completed" }))?.state != "done")
    throw new Exception("A normal turn must link working and done to its original agent.");

var large = new PendingApproval { ApprovalId = "large", RunId = "run", Kind = ApprovalKind.Command,
    Detail = new string('x', 960000), Decision = ApprovalDecision.Reject, Note = new string('n', 100000) };
var small = large with { ApprovalId = "small", Detail = "Run tests", Note = "Wait" };
var page = HostMethods.DecisionPage([large, small], 4);
if (page.NextOffset != 5 || page.Approvals.Single().Decision != ApprovalDecision.Reject ||
    JsonSerializer.SerializeToUtf8Bytes(page, ProtocolWire.Options).Length >= PipeFraming.MaxBytes)
    throw new Exception("An oversized decision must retain its outcome and leave older decisions reachable.");
if (HostMethods.DecisionPage([small, large], 0).Approvals.Single() != small ||
    HostMethods.DecisionPage([small], 1).NextOffset != null)
    throw new Exception("History must preserve complete smaller decisions and stop at the end.");
var name = args[0];
var store = new SqliteEventStore(Path.Combine(args[1], "events.db"));
EventData Event(string type, object payload) => new(Guid.NewGuid().ToString("N"), type, new("user", "owner"),
    DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(payload));
store.Append("run", 0,
    Event("run.created", new { crewId = "crew", crewSnapshotHash = "snapshot", goal = "test", workspace = "workspace" }),
    Event("run.state_changed", new { from = "planned", to = "running", reason = "started" }),
    Event("run.state_changed", new { from = "running", to = "paused", reason = "paused" }));
var journal = new CommittedEvents(args[1]);
store.Append("old-stage", 0,
    Event("run.created", new { crewId = "crew", crewSnapshotHash = "snapshot", goal = "test", workspace = "workspace" }),
    Event("rolecrew.handoff.started", new { handoffId = "h", fromAgent = "lead", toAgent = "reviewer", task = "Read", inputs = Array.Empty<string>() }),
    Event("rolecrew.handoff.completed", new { handoffId = "h", artifactId = "a", status = "completed" }));
using (var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
{
    await foreach (var item in journal.ReadAsync("old-stage", 2, limit.Token))
    {
        if (item.Deserialize<WireEvent>(ProtocolWire.Options)?.Stage is not { FromAgent: "reviewer", ToAgent: "lead", State: "done" })
            throw new Exception("Resumed handoff lost its sender.");
        break;
    }
}
using var stop = new CancellationTokenSource();
var server = new PipeRpcServer(name, "fixture-token", new Fixture(), Read, journal.LastSequence, new CoreLog(args[1], text => text.Replace("fixture-secret", "[redacted]")));
await server.RunAsync(stop.Token, () => Console.WriteLine("READY"));
async IAsyncEnumerable<WireEvent> Read(string run, long after, [EnumeratorCancellation] CancellationToken ct)
{
    await foreach (var json in journal.ReadAsync(run, after, ct))
    {
        yield return json.Deserialize<WireEvent>(ProtocolWire.Options)!;
        await Task.Delay(40, ct);
    }
}
sealed class Fixture : RpcServerStub
{
    // An engine validation message reaches the owner as written; an unexpected failure is logged and summarised.
    public override Task<RunSummary> RunsStartAsync(StartRun parameters, CancellationToken ct) =>
        throw new ArgumentException("Choose a folder that is a git repository.", nameof(parameters));
    public override Task<RunSummary> RunsGetAsync(RunKey parameters, CancellationToken ct) =>
        throw new InvalidOperationException("Command failed with exit 128: internal-detail fixture-secret");
    public override async Task<SpanList> InspectorSpansAsync(TraceRequest parameters, CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct);
        return new() { Spans = [] };
    }
}

sealed class CancelAfterHeaderStream(CancellationTokenSource subscription) : MemoryStream
{
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
    {
        await base.WriteAsync(buffer, ct);
        if (!subscription.IsCancellationRequested) subscription.Cancel();
    }
}
