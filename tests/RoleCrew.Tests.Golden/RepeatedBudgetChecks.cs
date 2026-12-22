using RoleCrew.Engine;
using RoleCrew.Runtimes.Fake;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private static async Task RepeatedBudgetChecks()
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-repeat-").FullName;
        try
        {
            var crews = new CrewLibrary(folder, folder);
            // Keep the v0.4.0 limit so this test still crosses it after the shipped defaults change.
            var writer = crews.Get("writer-critic", default);
            crews.Save("writer-critic", writer.Yaml.Replace("64000", "16000"), default);
            const string reply = "turns: [[{text: Done}, {usage: {tokensIn: 900, tokensOut: 100, usd: 0}}]]";
            var scripts = new Dictionary<string, string>
            {
                ["assistant"] = reply,
                ["draft-writer"] = reply,
                ["draft-critic"] = reply.Replace("Done", "Huddle complete")
            };
            var clock = new FixtureClock();
            int sequence = 0;
            string NextId() => $"repeat-{Interlocked.Increment(ref sequence)}";
            using var runs = new RunService(folder, _ => new FakeRuntime(scripts, clock, NextId), clock: clock, nextId: NextId);
            // Each speaker settles 1,000 tokens. Both series exceed 16,000 in this one profile.
            foreach (var crew in new string?[] { "writer-critic", null })
            {
                string[] speakers = crew == null ? ["assistant"] : ["draft-writer", "draft-critic"];
                for (var i = 1; i <= 20; i++)
                {
                    var id = runs.Start("ollama:local", "rolecrew:text-only", "Say hi.", null, 0, crews, crew).RunId;
                    foreach (var speaker in speakers)
                    {
                        if (runs.Get(id).State != "awaiting_approval" || runs.Preview(id).Request.AgentId != speaker)
                            throw new Exception($"{crew ?? "Single agent"} run {i} did not reach {speaker}: {runs.Get(id).EndDetail}");
                        var preview = runs.Preview(id);
                        runs.Approve(preview.PreviewId, preview.ConsentScope);
                        await runs.WaitAsync(id).WaitAsync(Patience);
                    }
                    if (runs.Get(id).State != "completed")
                        throw new Exception($"{crew ?? "Single agent"} run {i} stopped: {runs.Get(id).EndDetail}");
                }
                Console.WriteLine($"PASS 20 runs of {crew ?? "Single agent"} in one profile");
            }
        }
        finally { Directory.Delete(folder, true); }
    }
}
