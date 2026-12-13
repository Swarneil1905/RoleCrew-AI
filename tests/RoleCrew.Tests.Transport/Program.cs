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
var name = args[0];
var store = new SqliteEventStore(Path.Combine(args[1], "events.db"));
EventData Event(string type, object payload) => new(Guid.NewGuid().ToString("N"), type, new("user", "owner"),
    DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(payload));
store.Append("run", 0,
    Event("run.created", new { crewId = "crew", crewSnapshotHash = "snapshot", goal = "test", workspace = "workspace" }),
    Event("run.state_changed", new { from = "planned", to = "running", reason = "started" }),
    Event("run.state_changed", new { from = "running", to = "paused", reason = "paused" }));
var journal = new CommittedEvents(args[1]);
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
