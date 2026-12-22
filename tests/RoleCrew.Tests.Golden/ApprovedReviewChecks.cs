using System.Net;
using System.Text;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    // Exercise the HTTP adapter and the actual dispatch and file approval paths without a live model.
    private sealed class ReviewProvider(bool delegation, bool multiple) : HttpMessageHandler
    {
        internal readonly List<(string Model, string Packet, string[] Tools)> Calls = [];
        private static object Tool(string name, object arguments) => new { function = new { name, arguments } };
        private static object Tools(params object[] calls) => new { content = "", tool_calls = calls };
        private static object Write(string path, string content) => Tool("propose_write", new { path, content });
        private static object Read(string path) => Tool("read_file", new { path });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var root = body.RootElement;
            var model = root.GetProperty("model").GetString()!;
            var packet = root.GetProperty("messages").EnumerateArray().Last().GetProperty("content").GetString()!;
            Calls.Add((model, packet, root.TryGetProperty("tools", out var tools) ? tools.EnumerateArray()
                .Select(t => t.GetProperty("function").GetProperty("name").GetString()!).ToArray() : []));
            var number = Calls.Count(c => c.Model == model);
            object message = (model, number) switch
            {
                ("local-lead", 1) when multiple => Tools(Write("large.txt", new string('a', 12000) + "cut here\n")),
                ("local-lead", 2) when multiple => Tools(Tool("delegate", new { agent = "reviewer", task = "Check the files." })),
                ("local-lead", _) when multiple => new { content = "Review complete." },
                ("local-lead", 1) => Tools(Read("draft.txt"), Write("draft.txt", "first edit\n"), Read("draft.txt")),
                ("local-lead", 2) => Tools(Read("draft.txt")),
                ("local-lead", 3) => Tools(Write("draft.txt", packet.EndsWith("read_file returned\nfirst edit\n", StringComparison.Ordinal)
                    ? "first edit\nsecond edit\n" : "lost first edit\n"), Write("new.txt", "findme\n"), Write("declined.txt", "forbidden draft\n")),
                ("local-lead", 4) when delegation => Tools(Tool("delegate", new { agent = "reviewer", task = "Check the files." })),
                ("local-reviewer", 1) => Tools(Read("draft.txt"), Read("new.txt"), Tool("list_files", new { }),
                    Tool("search", new { query = "findme" }), Read("declined.txt")),
                ("local-reviewer", 2) when delegation && !multiple => new { content = "  " },
                ("local-reviewer", _) => new { content = "Reviewed the files." },
                _ => new { content = "Ready for review." }
            };
            var reply = JsonSerializer.Serialize(new { model, done = true, prompt_eval_count = 5, eval_count = 3, message });
            return new(HttpStatusCode.OK) { Content = new StringContent(reply + "\n", Encoding.UTF8, "application/x-ndjson") };
        }
    }

    private static async Task ApprovedReviewChecks()
    {
        await ReviewApprovedFiles(false, false);
        await ReviewApprovedFiles(true, false);
        await ReviewApprovedFiles(false, true);
        await ReviewApprovedFiles(false, true, multiple: true);
        Console.WriteLine("PASS approved files, diffs, rejection, repeated edits and read-only review in huddle and delegation");
    }

    private static async Task ReviewApprovedFiles(bool plain, bool delegation, bool multiple = false)
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-review-files-").FullName;
        var work = Directory.CreateDirectory(Path.Combine(folder, "work")).FullName;
        if (plain) File.WriteAllText(Path.Combine(work, "draft.txt"), "original\n");
        else MakeRepository(work, ("draft.txt", "original\n"));
        using var provider = new ReviewProvider(delegation, multiple);
        RunService Open() => new(folder, model => new ModelRuntime(new(model.Provider, model.Model, model.Endpoint, model.MaxOutputTokens),
            _ => throw new Exception("No credentials expected."), provider));
        var runs = Open();
        try
        {
            var agents = new AgentLibrary(folder, folder);
            foreach (var id in new[] { "lead", "reviewer", "other" })
                agents.Save(id, $"---\nname: {id}\ndescription: Member\nmodel: local-{id}\n---\nWork.", default);
            var crews = new CrewLibrary(folder, folder);
            var mode = delegation ? "delegation" : "huddle\nspeakerSelection: round-robin";
            var second = multiple ? ", { agent: other, access: write, worktree: second }" : "";
            crews.Save("review", $"name: review\nmode: {mode}\nmain: {{ agent: lead, access: write }}\nsubagents: [{{ agent: reviewer, access: read }}{second}]\n", default);
            var run = runs.Start("ollama:default", work, "Review the draft.", 128000, 0, crews, "review").RunId;
            var shown = new List<string>();
            var answered = new HashSet<string>();
            bool restarted = false;
            using var timeout = new CancellationTokenSource(Patience);
            while (runs.Get(run).State is not ("completed" or "failed" or "cancelled"))
            {
                var pending = runs.PendingApprovals(run);
                if (pending.Count == 0) { await Task.Delay(20, timeout.Token); continue; }
                var row = pending.Single();
                var id = row.GetProperty("approvalId").GetString()!;
                if (!answered.Add(id)) { await Task.Delay(20, timeout.Token); continue; }
                if (row.GetProperty("kind").GetString() == "write")
                {
                    var reject = row.GetProperty("files")[0].GetString() == "declined.txt";
                    runs.Decide(id, reject ? "reject" : "approve", null, null, null);
                    continue;
                }
                if (plain && !restarted && provider.Calls.Count == 3)
                {
                    answered.Remove(id);
                    await runs.WaitAsync(run).WaitAsync(timeout.Token);
                    runs.Dispose();
                    runs = Open();
                    restarted = true;
                    if (runs.Get(run).State == "paused") runs.Resume(run);
                    continue;
                }
                var preview = runs.PreviewJson(row.GetProperty("previewId").GetString()!);
                if (delegation && !multiple && provider.Calls.Count == 3)
                    runs.PostMessage(run, ["reviewer"], "Verify both edits.");
                shown.Add(preview.GetProperty("packet").GetString()!);
                runs.Decide(id, "approve", null, preview.GetProperty("consentScope").GetString(), null);
            }
            var calls = provider.Calls;
            var reviewer = calls.Where(c => c.Model == "local-reviewer").ToArray();
            var expectedCalls = delegation && !multiple ? 3 : 2;
            Expect(reviewer.Length == expectedCalls && runs.Get(run).State == "completed", $"Review failed ({mode}): {runs.Get(run).EndDetail}, calls {calls.Count}.");
            if (expectedCalls == 3)
                Expect(reviewer[1].Packet == reviewer[2].Packet && calls.Count(c => c.Model == "local-lead") == 5,
                    "Retrying the reviewer must retain the tool results without repeating the lead or its writes.");
            Expect(shown.SequenceEqual(calls.Select(c => c.Packet)), "The provider received different text from Show what will be sent.");
            Expect(reviewer.All(c => c.Tools.Order().SequenceEqual(new[] { "list_files", "read_file", "search" })), "Reviewers must get only read tools.");
            var packet = reviewer[0].Packet;
            if (delegation)
            {
                var spans = runs.InspectSpans(run, default);
                var handoff = spans.Single(s => s.Name == "handoff");
                Expect(spans.Count(s => s.Name == "invoke_agent" && s.ParentSpanId == handoff.SpanId) == expectedCalls,
                    "All review calls must belong to the delegated handoff.");
                var stage = new StageProjection();
                var journal = new SqliteEventStore(Path.Combine(folder, "events.db"));
                var links = journal.Read(run).Select(e => stage.Append(e.Data.Type, e.Data.Payload)).OfType<StageProjection.Link>()
                    .Where(l => (l.fromAgent == "reviewer" || l.toAgent == "reviewer") && l.state != "waiting").ToArray();
                Expect(links.Select(l => l.label).SequenceEqual(["Handed off", "Returned"]), "Reading files must not start a second handoff.");
            }
            if (delegation && !multiple)
                Expect(reviewer.All(c => c.Packet.Split("Verify both edits.").Length == 2),
                    "Include the owner's note once per reviewer packet.");
            if (multiple)
            {
                Expect(packet.Contains("Writer: lead\nFile: large.txt") && packet.Contains("truncated") &&
                    packet.Length < 8500 && !packet.Contains("cut here"), "An oversized approved diff must be bounded and marked.");
                Expect(reviewer[1].Packet.Contains("list_files returned\ndraft.txt\n\n") && !reviewer[1].Packet.Contains("draft.txt\nlarge.txt"),
                    "Reviewers should read HEAD when the crew has multiple writers.");
                return;
            }
            Expect(calls.Count > 1 && calls[1].Packet.Contains("read_file returned\nfirst edit\n"), "Same-turn reads missed the approved edit.");
            Expect(calls[2].Packet.EndsWith("read_file returned\nfirst edit\n", StringComparison.Ordinal), "Next turn read the original file.");
            Expect(packet.Contains("lead") && packet.Contains("draft.txt") && packet.Contains("-original") && packet.Contains("+first edit") &&
                packet.Contains("+second edit") && packet.Contains("new.txt") && packet.Contains("+findme") && !packet.Contains("forbidden draft"),
                "The reviewer must see the approved diffs and no rejected patch.");
            var results = reviewer[1].Packet;
            Expect(results.Contains("read_file returned\nfirst edit\nsecond edit") && results.Contains("read_file returned\nfindme") &&
                results.Contains("list_files returned\ndraft.txt\nnew.txt") && results.Contains("search returned\nnew.txt:1: findme") &&
                results.Contains("read_file failed\nNo such file") && !results.Contains("forbidden draft"), "Review tools did not see the approved snapshot.");
            Expect((!plain || restarted) && File.ReadAllText(Path.Combine(work, "draft.txt")).Trim() == "original" &&
                !File.Exists(Path.Combine(work, "new.txt")) && !File.Exists(Path.Combine(work, "declined.txt")), "The owner's files changed.");
        }
        finally { runs.Dispose(); DeleteTree(folder); }
    }
}
