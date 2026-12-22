using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Host;
using RoleCrew.Protocol;
using RoleCrew.Runtimes.Fake;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private static async Task RaisedBudgetChecks()
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-raise-").FullName;
        try
        {
            const string crew = "analyst-debate";
            var crews = new CrewLibrary(folder, folder);
            var yaml = System.Text.RegularExpressions.Regex.Replace(crews.Get(crew, default).Yaml, @"maxTokens: \d+", "maxTokens: 16000");
            crews.Save(crew, yaml, default);
            var clock = new FixtureClock();
            int sequence = 0;
            string NextId() => $"raise-{Interlocked.Increment(ref sequence)}";
            var scripts = new Dictionary<string, string>
            {
                ["debate-analyst"] = "turns: [[{text: Answer}, {usage: {tokensIn: 15000, tokensOut: 1000, usd: 0}}]]",
                ["debate-skeptic"] = "turns: [[{text: Review}, {usage: {tokensIn: 15000, tokensOut: 1000, usd: 0}}]]"
            };
            using var stop = new CancellationTokenSource();
            using var runs = new RunService(folder, _ => new FakeRuntime(scripts, clock, NextId), crewLibrary: crews, clock: clock, nextId: NextId);
            var host = new HostMethods(stop, new ProfileCredentials(folder), runs) { Crews = crews };

            async Task<string> Increase(string run) =>
                (await host.RunsPrepareBudgetIncreaseAsync(new() { RunId = run }, default)).IncreaseId;

            async Task<string> Launch(long? tokens = null, string? increase = null, string goal = "Check attendance", string usd = "0")
            {
                var json = JsonSerializer.Serialize(new { crewId = "ollama:local", crewFile = crew, workspaceId = "rolecrew:text-only", goal,
                    budget = tokens == null ? null : new { maxTokens = tokens, maxUsd = usd }, budgetIncreaseId = increase });
                var request = JsonSerializer.Deserialize<StartRun>(json, ProtocolWire.Options)!;
                return (await host.RunsStartAsync(request, default)).RunId;
            }
            async Task Refuse(long tokens, string? increase, string goal = "Check attendance", string usd = "0")
            {
                try { await Launch(tokens, increase, goal, usd); }
                catch (ArgumentException) { return; }
                throw new Exception("An unapproved budget increase started a run.");
            }
            async Task Speak(string id, bool crossesHalf)
            {
                var preview = runs.Preview(id);
                runs.Approve(preview.PreviewId, preview.ConsentScope);
                if (crossesHalf)
                {
                    var ask = await NextRuntimeApproval(runs, id);
                    if (ask.GetProperty("kind").GetString() != "budget") throw new Exception("Expected the halfway prompt.");
                    runs.Decide(ask.GetProperty("approvalId").GetString()!, "approve", null, null, null);
                }
                await runs.WaitAsync(id).WaitAsync(Patience);
            }

            var original = await Launch();
            await Refuse(32000, null);
            try { await Increase(original); throw new Exception("A live run cannot authorize an increase."); }
            catch (ArgumentException) { }
            await Speak(original, true);
            if (runs.Get(original) is not { EndReason: "budget", MaxTokens: 16000 })
                throw new Exception("The saved limit must stop the first run.");
            await Refuse(32000, original);
            await Refuse(33000, await Increase(original));
            await Refuse(32000, await Increase(original), "Different goal");
            await Refuse(32000, await Increase(original), usd: "20");
            var increase = await Increase(original);
            var raised = await Launch(32000, increase);
            await Refuse(32000, increase);
            if (runs.Preview(raised).Request.CrewBudget.MaxTokens != 32000 || runs.Get(raised).MaxTokens != 32000)
                throw new Exception("The larger budget did not reach both limits.");
            await Speak(raised, false);
            if (runs.Preview(raised).Request.AgentId != "debate-skeptic")
                throw new Exception("The previous 16,000-token cap blocked the second speaker.");
            await Speak(raised, true);
            if (runs.Get(raised).EndReason != "budget" || !runs.Get(raised).EndDetail!.Contains("32000"))
                throw new Exception("The editor should stop at the new 32,000-token cap.");
            if (crews.Get(crew, default).Yaml != yaml || runs.Get(await Launch()).MaxTokens != 16000)
                throw new Exception("A one-run increase changed the saved crew or the next run.");
            var lowered = await Launch(32000, await Increase(original));
            crews.Save(crew, yaml.Replace("16000", "128"), default);
            await Speak(lowered, false);
            if (runs.Get(lowered).EndReason != "budget") throw new Exception("A later cut to the saved cap must take effect.");
            Console.WriteLine("PASS one-run budget increase from 16000 to 32000, refusal, isolation and live cap");
        }
        finally { Directory.Delete(folder, true); }
    }
}
