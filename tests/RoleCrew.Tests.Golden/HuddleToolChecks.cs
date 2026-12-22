using System.Net;
using System.Text;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    // The lead reads the file, proposes the fix, then replies; the reviewer only replies. Each request is one scripted answer.
    private sealed class ToolHuddleOllama : HttpMessageHandler
    {
        internal List<(string Model, string Packet)> Calls { get; } = [];
        private int leadCalls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var model = body.RootElement.GetProperty("model").GetString()!;
            Calls.Add((model, body.RootElement.GetProperty("messages").EnumerateArray().Last().GetProperty("content").GetString()!));
            object message = model != "local-lead" ? new { content = "The loop now starts at 0. Approved." } : ++leadCalls switch
            {
                1 => Call("read_file", new { path = "src/sum.js" }),
                2 => Call("propose_write", new { path = "src/sum.js", content = "for (let i = 0; i < list.length; i++) total += list[i];\n" }),
                _ => new { content = "Fixed: the loop skipped the first element." }
            };
            var reply = JsonSerializer.Serialize(new { model, done = true, prompt_eval_count = 3, eval_count = 2, message });
            return new(HttpStatusCode.OK) { Content = new StringContent(reply + "\n", Encoding.UTF8, "application/x-ndjson") };
        }

        private static object Call(string name, object arguments) => new { content = "", tool_calls = new[] { new { function = new { name, arguments } } } };
    }

    // QA-13: in a huddle, a member that calls tools gets their results and continues before the next speaker is chosen.
    private static async Task HuddleToolChecks()
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-huddle-tools-").FullName;
        var repo = MakeRepository(Path.Combine(folder, "work"), ("src/sum.js", "for (let i = 1; i < list.length; i++) total += list[i];\n"));
        var agents = new AgentLibrary(folder, folder);
        var crews = new CrewLibrary(folder, folder);
        using var provider = new ToolHuddleOllama();
        var runs = new RunService(folder, model => new ModelRuntime(new(model.Provider, model.Model, model.Endpoint, model.MaxOutputTokens),
            _ => throw new Exception("Local runs must not access provider keys."), provider));
        try
        {
            foreach (var id in new[] { "lead", "reviewer" })
                agents.Save(id, $"---\nname: {id}\ndescription: Member\nmodel: local-{id}\n---\nWork.", default);
            crews.Save("fix", "name: fix\nmode: huddle\nspeakerSelection: round-robin\nmain:\n  agent: lead\n  access: write\nsubagents:\n  - agent: reviewer\n    access: read\n", default);
            var run = runs.Start("ollama:default", repo, "sum skips the first element. Fix it.", 32000, 0, crews, "fix").RunId;
            var journal = new SqliteEventStore(Path.Combine(folder, "events.db"));
            // Act as the owner: approve each dispatch preview and each write until the huddle ends.
            for (var i = 0; i < 400 && runs.Get(run).State is not ("completed" or "failed" or "cancelled"); ++i)
            {
                var pending = runs.PendingApprovals(run);
                if (pending.FirstOrDefault(p => p.GetProperty("kind").GetString() == "write") is { ValueKind: JsonValueKind.Object } write)
                    runs.Decide(write.GetProperty("approvalId").GetString()!, "approve", null, null, null);
                else if (runs.Get(run).State == "awaiting_approval" && pending.Count > 0)
                {
                    var preview = runs.Preview(run);
                    runs.Approve(preview.PreviewId, preview.ConsentScope);
                }
                else await Task.Delay(50);
            }
            var view = runs.Get(run);
            Expect(view.State == "completed" && view.EndReason == "round_limit", $"The huddle did not end at its round limit: {view.State} {view.EndReason}.");
            Expect(provider.Calls.Select(c => c.Model).SequenceEqual(["local-lead", "local-lead", "local-lead", "local-reviewer"]),
                "The lead must continue after each tool call, and the reviewer speak once after it: " + string.Join(", ", provider.Calls.Select(c => c.Model)));
            Expect(provider.Calls[1].Packet.Contains("read_file returned") && provider.Calls[1].Packet.Contains("let i = 1"),
                "The lead's follow-up must carry what read_file returned.");
            Expect(provider.Calls[3].Packet.Contains("Fixed: the loop skipped the first element."), "The reviewer must see the lead's reply in the thread.");
            Expect(GitOut(repo, "show", $"rolecrew/{run}/lead:src/sum.js").Contains("let i = 0"), "The proposed fix must land on the lead's branch.");
            var events = journal.Read(run);
            Expect(events.Count(e => e.Data.Type == "rolecrew.huddle.continued") == 2 &&
                events.Where(e => e.Data.Type == "rolecrew.huddle.speaker_selected").Select(e => e.Data.Payload.GetProperty("agentId").GetString())
                    .SequenceEqual(["lead", "reviewer"]), "Two continuations and two speaker selections (lead, then reviewer) were expected.");
            Expect(events.Where(e => e.Data.Type == "rolecrew.workspace.diff_updated").Any(e => e.Data.Payload.GetProperty("state").GetString() == "applied"),
                "The write must be recorded as applied.");
            var before = GitOut(repo, "rev-parse", "HEAD");
            var kept = runs.Accept(run);
            Expect(kept.EndReason == "accepted" && kept.EndDetail!.Contains($"rolecrew/{run}/lead") &&
                kept.EndDetail.Contains(view.EndDetail!), "Keep must identify the Git branch and retain the stop reason.");
            Expect(GitOut(repo, "rev-parse", "HEAD") == before, "Keeping a change must never merge it.");
            GitOut(repo, "merge", "--", $"rolecrew/{run}/lead");
            Expect(GitOut(repo, "show", "HEAD:src/sum.js").Contains("let i = 0"), "The copied merge command must work in the smoke repo.");
        }
        finally { runs.Dispose(); DeleteTree(folder); }
        Console.WriteLine("PASS a huddle member continues after its tool results before the next speaker");
    }
}
