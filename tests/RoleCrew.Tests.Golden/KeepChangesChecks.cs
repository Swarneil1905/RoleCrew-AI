using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private static async Task KeepChangesChecks()
    {
        foreach (var scenario in new[] { "round_limit", "budget", "owner_stopped", "edited", "rejected", "proposed" })
            await KeepPlainChanges(scenario);
        Console.WriteLine("PASS keep approved changes after a limit or stop, backups, owner edits, restart and refusal");
    }

    private static async Task KeepPlainChanges(string scenario)
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-keep-").FullName;
        var work = Directory.CreateDirectory(Path.Combine(folder, "work")).FullName;
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(work, "src")).FullName, "sum.js");
        const string original = "for (let i = 1; i < list.length; i++) total += list[i];\n";
        File.WriteAllText(file, original);
        var agents = new AgentLibrary(folder, folder);
        var crews = new CrewLibrary(folder, folder);
        var clock = new FixtureClock();
        int sequence = 0;
        string NextId() => $"keep-{Interlocked.Increment(ref sequence)}";
        using var provider = new ToolHuddleOllama();
        RunService Engine() => new(folder, model => new ModelRuntime(new(model.Provider, model.Model, model.Endpoint, model.MaxOutputTokens),
            _ => throw new Exception("Local runs must not access provider keys."), provider),
            crewLibrary: crews, clock: clock, nextId: NextId);
        try
        {
            foreach (var id in new[] { "lead", "reviewer" })
                agents.Save(id, $"---\nname: {id}\ndescription: Member\nmodel: local-{id}\n---\nWork.", default);
            const string yaml = "name: fix\nmode: huddle\nspeakerSelection: round-robin\nmain: { agent: lead, access: write }\nsubagents: [{ agent: reviewer, access: read }]\n";
            crews.Save("fix", yaml, default);
            string run, reason;
            using (var runs = Engine())
            {
                run = runs.Start("ollama:default", work, "Fix the sum.", 32000, 0, crews, "fix").RunId;
                async Task Dispatch()
                {
                    var preview = runs.Preview(run);
                    runs.Approve(preview.PreviewId, preview.ConsentScope);
                    await runs.WaitAsync(run).WaitAsync(Patience);
                }
                await Dispatch();
                var write = runs.Preview(run);
                runs.Approve(write.PreviewId, write.ConsentScope);
                var ask = await NextRuntimeApproval(runs, run);
                Expect(ask.GetProperty("kind").GetString() == "write", "Expected a file approval.");
                if (scenario != "proposed")
                {
                    runs.Decide(ask.GetProperty("approvalId").GetString()!, scenario == "rejected" ? "reject" : "approve", null, null, null);
                    await runs.WaitAsync(run).WaitAsync(Patience);
                }
                if (scenario is "proposed" or "owner_stopped" or "rejected")
                    await runs.StopAsync(run);
                else if (scenario == "budget")
                {
                    crews.Save("fix", yaml + "maxTokens: 128\n", default);
                    await Dispatch();
                }
                else { await Dispatch(); await Dispatch(); }
                var view = runs.Get(run);
                var expected = scenario switch { "budget" => "budget", "round_limit" or "edited" => "round_limit", _ => "owner_stopped" };
                Expect(view.EndReason == expected, $"{scenario} ended as {view.EndReason} instead of {expected}.");
                reason = view.EndDetail!;
                Expect(File.ReadAllText(file) == original, "Only Keep changes may touch the owner's folder.");
            }
            var backup = Path.Combine(folder, "backups", run, "src", "sum.js");
            if (scenario == "edited") File.WriteAllText(file, "Owner edit");
            var journal = new SqliteEventStore(Path.Combine(folder, "events.db"));
            int Accepted() => journal.Read(run).Count(e => e.Data.Type == "rolecrew.run.ended" &&
                e.Data.Payload.GetProperty("reason").GetString() == "accepted");
            using (var reopened = Engine())
            {
                if (scenario is "proposed" or "rejected")
                {
                    try { reopened.Accept(run); throw new Exception($"Kept {scenario} changes."); } catch (InvalidOperationException) { }
                    Expect(Accepted() == 0 && File.ReadAllText(file) == original && !File.Exists(backup), "Nothing approved means nothing copied.");
                    return;
                }
                var result = reopened.Accept(run);
                Expect(result.EndReason == "accepted" && result.EndDetail!.Contains(reason) && result.EndDetail.Contains(work),
                    "Acceptance must preserve the stop reason and name the folder.");
                if (scenario == "edited")
                    Expect(File.ReadAllText(file) == "Owner edit" && !File.Exists(backup) && result.EndDetail!.Contains("src/sum.js"),
                        "Keep changes must name and skip the owner's edit.");
                else
                    Expect(File.ReadAllText(file).Contains("let i = 0") && File.ReadAllText(backup) == original,
                        "Keep changes must copy the approved file and back up its original.");
            }
            File.WriteAllText(file, "Edited after keeping");
            using var again = Engine();
            try { again.Accept(run); } catch (InvalidOperationException) { }
            Expect(Accepted() == 1 && File.ReadAllText(file) == "Edited after keeping" && again.Get(run).EndReason == "accepted",
                "A second Keep after restart must not record or copy twice.");
        }
        finally { DeleteTree(folder); }
    }
}
