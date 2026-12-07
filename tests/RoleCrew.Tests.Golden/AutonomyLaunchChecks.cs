using System.Text.Json;
using RoleCrew.Domain;
using RoleCrew.Engine;
using RoleCrew.Host;
using RoleCrew.Protocol;
using RoleCrew.Runtimes.Fake;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    // Started through the production runs.start host method with a crew file, not the engine harness.
    private static async Task AutonomyLaunchChecks()
    {
        const string script = """
            turns:
            - - permission: {kind: write, detail: First write, paths: [a.md]}
              - permission: {kind: command, detail: Run tests}
              - permission: {kind: write, detail: Second write, paths: [b.md]}
              - usage: {tokensIn: 3000, tokensOut: 3000}
              - text: Done
            """;
        var cases = new (string Yaml, AutonomyLevel Level, string[] Asked)[]
        {
            ("watch-only", AutonomyLevel.WatchOnly, []),
            ("approve-key-steps", AutonomyLevel.ApproveKeySteps, ["write", "command", "budget"]),
            ("approve-everything", AutonomyLevel.ApproveEverything, ["write", "command", "write", "budget"]),
        };
        foreach (var (name, level, asked) in cases)
        {
            var (root, host, engine) = await LaunchFixture(script);
            try
            {
                var started = await StartCrewRun(host, name);
                if (engine.AutonomyOf(started.RunId) != level) throw new Exception($"{name}: crew file level did not reach the run.");
                var preview = engine.Preview(started.RunId);
                if (preview.Request.AgentId != "lead" || preview.Request.Model != "auto" ||
                    !engine.UsesCrewTools(started.RunId) || engine.CrewWorkers(started.RunId)["analyst"] != "analyst-model")
                    throw new Exception("The selected crew roster and model must survive launch.");
                engine.Approve(preview.PreviewId, preview.ConsentScope);
                var seen = await AnswerAll(engine, started.RunId, "approve");
                if (engine.Get(started.RunId).State != "completed" || !seen.SequenceEqual(asked))
                    throw new Exception($"{name}: asked [{string.Join(",", seen)}], expected [{string.Join(",", asked)}], state {engine.Get(started.RunId).State}.");
            }
            finally { engine.Dispose(); Directory.Delete(root, true); }
        }
        {
            var (root, host, engine) = await LaunchFixture("turns: [[{text: Ready}]]");
            try
            {
                var first = await StartCrewRun(host, "watch-only");
                var preview = engine.Preview(first.RunId);
                var rule = engine.PendingApprovals(first.RunId).Single().GetProperty("savableRuleId").GetString()!;
                engine.Decide(preview.PreviewId, "approve", null, preview.ConsentScope, rule);
                await engine.WaitAsync(first.RunId);
                var second = await StartCrewRun(host, "approve-key-steps");
                if (engine.Get(second.RunId).State != "awaiting_approval" || second.CrewId == first.CrewId)
                    throw new Exception("Named crews on the same model must not share saved consent.");
                var differentBudget = await host.RunsStartAsync(new() { CrewId = "ollama:auto", CrewFile = "approve-everything",
                    WorkspaceId = "repo", Goal = "Do the work", Budget = new() { MaxTokens = 12000, MaxUsd = "0" } }, default);
                var separate = engine.Preview(differentBudget.RunId);
                engine.Approve(separate.PreviewId, separate.ConsentScope);
                await engine.WaitAsync(differentBudget.RunId);
                if (engine.Get(differentBudget.RunId).State != "completed")
                    throw new Exception("Named crews on the same model must have independent budget reservations.");
            }
            finally { engine.Dispose(); Directory.Delete(root, true); }
        }
        // A run without a crew file keeps approve-key-steps; an unknown crew file is refused.
        {
            var (root, host, engine) = await LaunchFixture(script);
            try
            {
                var plain = await host.RunsStartAsync(new() { CrewId = "ollama:auto", WorkspaceId = "repo", Goal = "Go",
                    Budget = new() { MaxTokens = 10000, MaxUsd = "0" } }, default);
                if (engine.AutonomyOf(plain.RunId) != AutonomyLevel.ApproveKeySteps) throw new Exception("No crew file must default to approve-key-steps.");
                try { await StartCrewRun(host, "ghost"); throw new Exception("Unknown crew file started a run."); } catch (KeyNotFoundException) { }
                var edited = Path.Combine(root, "user", ".rolecrew", "crews", "watch-only.yaml");
                File.WriteAllText(edited, File.ReadAllText(edited).Replace("agent: analyst", "agent: missing"));
                try { await StartCrewRun(host, "watch-only"); throw new Exception("Hand-edited invalid crew started."); } catch (InvalidDataException) { }
            }
            finally { engine.Dispose(); Directory.Delete(root, true); }
        }
        {
            var (root, host, engine) = await LaunchFixture("turns: [[{usage: {tokensIn: 5, tokensOut: 6, usd: 0.60}}]]");
            try
            {
                var run = (await host.RunsStartAsync(new() { CrewId = "ollama:auto", WorkspaceId = "repo", Goal = "Summarize",
                    Budget = new() { MaxTokens = 10000, MaxUsd = "1" } }, default)).RunId;
                var preview = engine.Preview(run);
                engine.Approve(preview.PreviewId, preview.ConsentScope);
                var asks = await AnswerAll(engine, run, "approve");
                if (!asks.SequenceEqual(["budget"])) throw new Exception("Crossing only the dollar budget must ask the owner.");
            }
            finally { engine.Dispose(); Directory.Delete(root, true); }
        }
        // The Settings default run budget arrives as the run budget. A 500-token run makes its first call inside the budget,
        // asks once it has used it, and a call that would go over ends the run as Stopped (budget) instead of failing.
        {
            var (root, host, engine) = await LaunchFixture("turns: [[{usage: {tokensIn: 300, tokensOut: 200}}]]");
            try
            {
                var run = (await host.RunsStartAsync(new() { CrewId = "ollama:auto", WorkspaceId = "repo", Goal = "Summarize",
                    Budget = new() { MaxTokens = 500, MaxUsd = "0" } }, default)).RunId;
                var preview = engine.Preview(run);
                if (preview.EstTokensIn + preview.EstTokensOut > 500) throw new Exception("The first call of a 500-token run must fit its budget.");
                engine.Approve(preview.PreviewId, preview.ConsentScope);
                for (var i = 0; i < 200 && engine.PendingApprovals(run).Count == 0; ++i) await Task.Delay(25);
                var ask = engine.PendingApprovals(run).Single();
                if (engine.Get(run).State != "awaiting_approval" || ask.GetProperty("kind").GetString() != "budget" ||
                    !ask.GetProperty("detail").GetString()!.Contains("500 token budget"))
                    throw new Exception("A run with a 500-token budget must pause and ask when it reaches 500 tokens.");
                var over = (await host.RunsStartAsync(new() { CrewId = "ollama:auto", WorkspaceId = "repo", Goal = new string('x', 600),
                    Budget = new() { MaxTokens = 500, MaxUsd = "0" } }, default)).RunId;
                var big = engine.Preview(over);
                engine.Approve(big.PreviewId, big.ConsentScope);
                if (engine.Get(over).State != "cancelled" || engine.Get(over).EndReason != "budget")
                    throw new Exception("A call that would go over the run budget must end the run as Stopped (budget).");
            }
            finally { engine.Dispose(); Directory.Delete(root, true); }
        }
        // Spawn is requested by the delegation path through one method, gated by level.
        foreach (var (name, level, _) in cases)
        {
            var (root, host, engine) = await LaunchFixture("turns: [[{delayMs: 4000}, {text: Done}]]");
            try
            {
                var run = (await StartCrewRun(host, name)).RunId;
                var preview = engine.Preview(run);
                engine.Approve(preview.PreviewId, preview.ConsentScope);
                foreach (var answer in level == AutonomyLevel.WatchOnly ? new[] { "approve" } : ["approve", "reject"])
                {
                    var request = await Retry(() => engine.RequestSpawnAsync(run, "analyst", "hash-" + answer, default));
                    if (level == AutonomyLevel.WatchOnly)
                    {
                        if (!await request.WaitAsync(TimeSpan.FromSeconds(5))) throw new Exception("watch-only spawn must proceed.");
                        continue;
                    }
                    JsonElement row;
                    try { row = await NextRuntimeApproval(engine, run); }
                    catch (OperationCanceledException) { throw new Exception($"{name}: spawn question never appeared: {request.Status} {request.Exception?.GetBaseException().Message}; run {engine.Get(run).State}."); }
                    if (row.GetProperty("kind").GetString() != "spawn" || !row.GetProperty("detail").GetString()!.Contains("analyst"))
                        throw new Exception($"{name}: spawn approval has the wrong kind or detail.");
                    engine.Decide(row.GetProperty("approvalId").GetString()!, answer, null, null, null);
                    if (await request.WaitAsync(TimeSpan.FromSeconds(5)) != (answer == "approve")) throw new Exception($"{name}: spawn answer {answer} not returned.");
                }
                // Ungated owner question for escalations: asks even at watch-only and resolves through Decide.
                var ask = await Retry(() => engine.RequestOwnerAsync(run, "every_step", "Need a decision", ["x"], default));
                JsonElement pending;
                try { pending = await NextRuntimeApproval(engine, run); }
                catch (OperationCanceledException) { throw new Exception($"{name}: owner question never appeared; run state {engine.Get(run).State}."); }
                engine.Decide(pending.GetProperty("approvalId").GetString()!, "approve", null, null, null);
                if (!await ask.WaitAsync(TimeSpan.FromSeconds(5))) throw new Exception("Owner question was not approved.");
                await engine.StopAsync(run);
            }
            finally { engine.Dispose(); Directory.Delete(root, true); }
        }
        Console.WriteLine("PASS crew-file autonomy reaches runs.start; write, shell, budget and spawn gate at each level");
    }

    private static async Task<JsonElement> NextRuntimeApproval(RunService engine, string run)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var row = engine.PendingApprovals(run).FirstOrDefault(x => x.TryGetProperty("turnId", out _));
            if (row.ValueKind != JsonValueKind.Undefined) return row;
            await Task.Delay(10, limit.Token);
        }
    }

    // The runtime attaches its lease a moment after approval; retry until the run is active.
    private static async Task<Task<bool>> Retry(Func<Task<bool>> request)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            try { return request(); }
            catch (InvalidOperationException) when (DateTime.UtcNow < until) { await Task.Delay(10); }
        }
    }

    private static async Task<List<string>> AnswerAll(RunService engine, string run, string decision)
    {
        var seen = new List<string>();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (engine.Get(run).State is not ("completed" or "failed" or "cancelled"))
        {
            var row = engine.PendingApprovals(run).FirstOrDefault(x => x.TryGetProperty("turnId", out _));
            if (row.ValueKind == JsonValueKind.Undefined) { await Task.Delay(10, limit.Token); continue; }
            seen.Add(row.GetProperty("kind").GetString()!);
            engine.Decide(row.GetProperty("approvalId").GetString()!, decision, null, null, null);
        }
        return seen;
    }

    private static Task<RunSummary> StartCrewRun(HostMethods host, string crewFile) =>
        host.RunsStartAsync(new() { CrewId = "ollama:auto", CrewFile = crewFile, WorkspaceId = "repo", Goal = "Do the work",
            Budget = new() { MaxTokens = 10000, MaxUsd = "0" } }, default);

    private static async Task<(string Root, HostMethods Host, RunService Engine)> LaunchFixture(string script)
    {
        var root = Path.Combine(Path.GetTempPath(), "rolecrew-launch-" + Guid.NewGuid().ToString("N"));
        var home = Path.Combine(root, "user"); var repo = Path.Combine(root, "repo");
        Directory.CreateDirectory(home); Directory.CreateDirectory(repo);
        var engine = new RunService(root, _ => new FakeRuntime(new Dictionary<string, string> { ["assistant"] = script, ["lead"] = script },
            TimeProvider.System, () => Guid.NewGuid().ToString("N")));
        var host = new HostMethods(new CancellationTokenSource(), new ProfileCredentials(root), engine)
            { Agents = new AgentLibrary(home, repo), Crews = new CrewLibrary(home, repo) };
        foreach (var agent in new[] { "lead", "analyst" })
            await host.AgentsSaveAsync(new AgentFile { AgentId = agent, Markdown = $"---\nname: {agent}\ndescription: {agent} role\nmodel: {(agent == "analyst" ? "ollama:analyst-model" : "inherit")}\n---\nWork.\n" }, default);
        foreach (var level in new[] { "watch-only", "approve-key-steps", "approve-everything" })
            await host.CrewsSaveAsync(new CrewFile { CrewId = level, Yaml = $"name: {level}\nautonomy: {level}\nmode: delegation\nmain:\n  agent: lead\n  access: write\nsubagents:\n  - agent: analyst\n    access: read\n" }, default);
        return (root, host, engine);
    }
}
