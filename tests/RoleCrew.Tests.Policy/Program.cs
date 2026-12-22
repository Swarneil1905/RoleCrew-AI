using RoleCrew.Domain;
using RoleCrew.EventStore;
using RoleCrew.Policy;

var directory = Path.Combine(Path.GetTempPath(), "rolecrew-policy-" + Guid.NewGuid());
Directory.CreateDirectory(directory);
try
{
    var path = Path.Combine(directory, "events.db");
    var policy = new DispatchPolicy(new SqliteEventStore(path));
    DispatchRequest Request(string run = "run", string crew = "crew") =>
        new(run, crew, "agent", "test", "model", "https://provider.invalid", "actual packet 世界", 100,
            1000, 1000, new(1, 1000), new(1, 1000));
    void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    void Denied(Action action) { try { action(); } catch (InvalidOperationException) { return; } throw new Exception("Expected denial"); }
    var preview = policy.Prepare(Request());
    var credential = "disposable-private-fixture";
    var guarded = new DispatchPolicy(new SqliteEventStore(path, knownSecrets: [credential]));
    Denied(() => guarded.Prepare(Request() with { Packet = "Do not send " + credential }));
    Denied(() => guarded.Prepare(Request() with { Endpoint = "https://provider.invalid/" + credential }));
    Assert(preview.Request.Packet == "actual packet 世界" && preview.EstUsd > 0, "packet and estimate");
    Denied(() => policy.Authorize(preview.PreviewId, "wrong"));
    Denied(() => policy.Authorize("invented", preview.ConsentScope));
    var unknown = policy.Prepare(Request() with { InputUsdPerMillion = null });
    Assert(unknown.EstUsd == null && unknown.PriceStatus == "unknown", "unknown is not free");
    Denied(() => policy.Authorize(unknown.PreviewId, unknown.ConsentScope));
    var authorized = policy.Authorize(preview.PreviewId, preview.ConsentScope);
    Assert(authorized == preview, "dispatch uses stored packet");
    Denied(() => policy.Authorize(preview.PreviewId, preview.ConsentScope));
    policy.Settle(preview.PreviewId, 10, 10, 0.02m);
    Denied(() => policy.Settle(preview.PreviewId, 0, 0, 0));
    var expensive = policy.Prepare(Request() with { MaxOutputTokens = 1000 });
    Denied(() => policy.Authorize(expensive.PreviewId, expensive.ConsentScope));
    var tokenLimit = policy.Prepare(Request("tokens", "tokencrew") with { RunBudget = new(100, 10) });
    Denied(() => policy.Authorize(tokenLimit.PreviewId, tokenLimit.ConsentScope));
    // Leave the run limit loose so only the crew's dollar ceiling can reject a second call.
    var shared = Request("parallel", "shared") with
        { MaxOutputTokens = 500, RunBudget = new(100, 10000), CrewBudget = new(1, 10000) };
    var candidates = Enumerable.Range(0, 8).Select(_ => policy.Prepare(shared)).ToArray();
    int winners = 0;
    await Task.WhenAll(candidates.Select(p => Task.Run(() => {
        try { new DispatchPolicy(new SqliteEventStore(path)).Authorize(p.PreviewId, p.ConsentScope); Interlocked.Increment(ref winners); }
        catch (DispatchBudgetExceededException) { }
    })));
    Assert(winners == 1, "concurrent crew reservations must serialize");
    var restart = new DispatchPolicy(new SqliteEventStore(path));
    var afterRestart = restart.Prepare(shared);
    Denied(() => restart.Authorize(afterRestart.PreviewId, afterRestart.ConsentScope));
    var changedBudget = policy.Prepare(shared with { CrewBudget = new(100, 10000) });
    Denied(() => policy.Authorize(changedBudget.PreviewId, changedBudget.ConsentScope));
    var independent = restart.Prepare(shared with { RunId = "independent" });
    restart.Authorize(independent.PreviewId, independent.ConsentScope);
    restart.Settle(independent.PreviewId, 10, 10, 1);
    var afterSpend = restart.Prepare(shared with { RunId = "after-spend" });
    restart.Authorize(afterSpend.PreviewId, afterSpend.ConsentScope);
    var missing = policy.Prepare(Request("missing", "missing-crew") with { MaxOutputTokens = 500 });
    policy.Authorize(missing.PreviewId, missing.ConsentScope);
    policy.Settle(missing.PreviewId, 0, 0, null);
    var afterMissing = restart.Prepare(Request("missing", "missing-crew") with { MaxOutputTokens = 500 });
    Denied(() => restart.Authorize(afterMissing.PreviewId, afterMissing.ConsentScope));
    restart.Settle(missing.PreviewId, null, null, 0);
    Denied(() => restart.Authorize(afterMissing.PreviewId, afterMissing.ConsentScope));
    restart.Settle(missing.PreviewId, 4, 8, 0.01m);
    restart.Authorize(afterMissing.PreviewId, afterMissing.ConsentScope);
    Denied(() => restart.Settle(missing.PreviewId, 4, 8, 0.01m));
    var runCandidates = Enumerable.Range(0, 8).Select(i => policy.Prepare(Request("same-run", "same-crew") with
        { MaxOutputTokens = 500, CrewBudget = new(100, 10000) })).ToArray();
    winners = 0;
    await Task.WhenAll(runCandidates.Select(p => Task.Run(() => {
        try { policy.Authorize(p.PreviewId, p.ConsentScope); Interlocked.Increment(ref winners); }
        catch (InvalidOperationException) { }
    })));
    Assert(winners == 1, "concurrent run reservations must serialize");
    var local = policy.Prepare(Request("local", "local") with { InputUsdPerMillion = 0, OutputUsdPerMillion = 0, RunBudget = new(0, 1000), CrewBudget = new(0, 1000) });
    Assert(local.EstUsd == 0 && local.PriceStatus == "known", "explicit free price");
    policy.Authorize(local.PreviewId, local.ConsentScope);
    policy.Settle(local.PreviewId, 5, 5, 0);
    var paid = restart.Prepare(Request("paid", "local"));
    restart.Authorize(paid.PreviewId, paid.ConsentScope);
    Console.WriteLine("Policy: consent, exact packet, unknown price, budgets, concurrency and restart passed.");
    AutonomyGateChecks.Run();
    return 0;
}
finally { Directory.Delete(directory, true); }
