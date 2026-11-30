using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using RoleCrew.Runtimes;
using RoleCrew.Runtimes.Fake;

var scripts = new Dictionary<string, string> {
    ["analyst"] = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "analyst.yaml")),
    ["delayed"] = "turns: [[{delayMs: 60000}, {text: ready}]]",
    ["timeout"] = "turns: [[{error: timeout}]]",
    ["limited"] = "turns: [[{error: 429}]]",
    ["bad-tool"] = """turns: [[{tool: {name: total, args: 'not-json'}}]]"""
};
var clock = new FakeTimeProvider();
IAgentRuntime Create(TimeProvider time)
{
    int id = 0;
    return new FakeRuntime(scripts, time, () => "fixture-" + Interlocked.Increment(ref id));
}
var runtime = Create(clock);
// The shared contract must reject broken adapters even when their text looks right.
var noUsage = new RuntimeEvent[] { new TextDelta("m", "answer"), new TurnEnded(StopReason.Completed) };
await RuntimeContract.MustReject(() => Task.Run(() => TurnContract.Verify(noUsage, StopReason.Completed)));
var orphanTool = new RuntimeEvent[] { new ToolCallCompleted("missing", true, null),
    new Usage(null, null, null, null), new TurnEnded(StopReason.Completed) };
await RuntimeContract.MustReject(() => Task.Run(() => TurnContract.Verify(orphanTool, StopReason.Completed)));
await ModelContract.Verify();
var ct = CancellationToken.None;
await RuntimeContract.Verify(runtime);
await AcpContract.Verify();
await using (var session = await runtime.StartSessionAsync(new("delayed"), ct))
{
    await using var stream = session.SendAsync(new("t1", "Wait"), ct).GetAsyncEnumerator();
    var pending = stream.MoveNextAsync().AsTask();
    RuntimeContract.Check(!pending.IsCompleted, "the script waits on the injected clock");
    clock.Advance(TimeSpan.FromSeconds(59));
    RuntimeContract.Check(!pending.IsCompleted, "the clock does not release the step early");
    clock.Advance(TimeSpan.FromSeconds(1));
    RuntimeContract.Check(await pending.WaitAsync(TimeSpan.FromSeconds(2)) && stream.Current is TextDelta { Text: "ready" },
        "advancing the clock releases the step without wall-clock sleep");
}
var first = await Transcript(Create(new FakeTimeProvider()));
var second = await Transcript(Create(new FakeTimeProvider()));
RuntimeContract.Check(first == second && first.Contains("fixture-1"), "fresh clocks and ID sequences reproduce the transcript");
// Scripts can record an applied change set beside a proposal; any other state is a script error.
var patchStates = new FakeRuntime(new Dictionary<string, string> {
    ["patches"] = "turns: [[{patch: {path: a.cs, added: 1, removed: 0, state: applied}}, {patch: {path: b.cs, added: 2, removed: 1}}]]"
}, new FakeTimeProvider(), () => "patch-" + Guid.NewGuid());
await using (var session = await patchStates.StartSessionAsync(new("patches"), ct))
{
    var recorded = new List<string>();
    await foreach (var item in session.SendAsync(new("t", "Patch"), ct)) if (item is FilePatch patch) recorded.Add(patch.Path + ":" + patch.State);
    RuntimeContract.Check(string.Join(",", recorded) == "a.cs:applied,b.cs:proposed", "scripted patches keep their recorded state");
}
try
{
    _ = new FakeRuntime(new Dictionary<string, string> {
        ["bad"] = "turns: [[{patch: {path: a.cs, added: 1, removed: 0, state: merged}}]]" }, new FakeTimeProvider(), () => "x");
    RuntimeContract.Check(false, "an unknown patch state is rejected");
}
catch (FormatException) { }
// A permission may cite an earlier patch in its turn, as Codex file approvals cite their fileChange item.
var cited = new FakeRuntime(new Dictionary<string, string> {
    ["cites"] = "turns: [[{patch: {id: fix, path: a.cs, added: 1, removed: 0}}, {permission: {kind: write, detail: Apply, paths: [a.cs], proposal: fix}}]]"
}, new FakeTimeProvider(), () => "cite-" + Guid.NewGuid());
await using (var session = await cited.StartSessionAsync(new("cites"), ct))
{
    string? proposal = null, asked = null;
    await foreach (var item in session.SendAsync(new("t", "Patch"), ct))
    {
        if (item is FilePatch patch) proposal = patch.ProposalId;
        if (item is PermissionRequested request) { asked = request.ProposalId; await session.RespondAsync(request.RequestId, ApprovalDecision.Approve, ct); }
    }
    RuntimeContract.Check(proposal != null && asked == proposal, "a scripted permission cites the patch it asks about");
}
foreach (var bad in new[] { "turns: [[{permission: {kind: write, detail: Apply, proposal: later}}, {patch: {id: later, path: a.cs, added: 1, removed: 0}}]]",
    "turns: [[{patch: {id: x, path: a.cs, added: 1, removed: 0}}, {patch: {id: x, path: b.cs, added: 1, removed: 0}}]]" })
    try
    {
        _ = new FakeRuntime(new Dictionary<string, string> { ["bad"] = bad }, new FakeTimeProvider(), () => "x");
        RuntimeContract.Check(false, "an unresolved or repeated patch citation is rejected");
    }
    catch (FormatException) { }
static async Task<string> Transcript(IAgentRuntime runtime)
{
    var result = new List<string>();
    await using var session = await runtime.StartSessionAsync(new("analyst"), default);
    await foreach (var item in session.SendAsync(new("turn", "Review"), default))
    {
        result.Add(JsonSerializer.Serialize(item, item.GetType()));
        if (item is PermissionRequested request) await session.RespondAsync(request.RequestId, ApprovalDecision.Approve, default);
    }
    return string.Join("\n", result);
}
