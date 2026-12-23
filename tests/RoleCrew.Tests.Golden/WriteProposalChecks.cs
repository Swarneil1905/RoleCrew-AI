using System.Net;
using System.Text;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private sealed class WriterOllama(string path = "src/Sales.cs", string content = "var header = StripBom(reader.ReadLine());\n") : HttpMessageHandler
    {
        internal HashSet<string> Tools { get; } = [];
        internal List<string> Packets { get; } = [];
        internal string Content { get; set; } = content;
        internal bool AskForReview { get; init; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Packets.Add(body.RootElement.GetProperty("messages").EnumerateArray().Last().GetProperty("content").GetString()!);
            if (body.RootElement.TryGetProperty("tools", out var offered))
                foreach (var tool in offered.EnumerateArray()) Tools.Add(tool.GetProperty("function").GetProperty("name").GetString()!);
            var calls = new List<object> { new { function = new { name = "propose_write", arguments = new { path, content = Content } } } };
            if (AskForReview) calls.Add(new { function = new { name = "request_review", arguments = new { summary = "Check cart", files = new[] { path } } } });
            var reply = new { model = "local-lead", done = true, prompt_eval_count = 3, eval_count = 2, message = new { content = "", tool_calls = calls } };
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(reply) + "\n", Encoding.UTF8, "application/x-ndjson") };
        }
    }

    // A writer proposes a file, the owner approves, and the change lands as one commit on the run's branch.
    private static async Task WriteProposalChecks()
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-write-").FullName;
        var repo = MakeRepository(Path.Combine(folder, "work"), ("src/Sales.cs", "var header = reader.ReadLine();\n"));
        var agents = new AgentLibrary(folder, folder);
        var crews = new CrewLibrary(folder, folder);
        using var provider = new WriterOllama();
        var runs = new RunService(folder, model => new ModelRuntime(new(model.Provider, model.Model, model.Endpoint, model.MaxOutputTokens),
            _ => throw new Exception("Local runs must not access provider keys."), provider));
        try
        {
            foreach (var id in new[] { "lead", "analyst", "coder" })
                agents.Save(id, $"---\nname: {id}\ndescription: Member\nmodel: local-{id}\n---\nWork.", default);
            crews.Save("sales", CrewYaml.Replace("mode: delegation", "mode: huddle"), default);
            var run = runs.Start("ollama:default", repo, "Fix the header bug.", 32000, 0, crews, "sales").RunId;
            var first = runs.Preview(run);
            runs.Approve(first.PreviewId, first.ConsentScope);
            JsonElement? write = null;
            for (var i = 0; i < 200 && write == null; ++i)
            {
                write = runs.PendingApprovals(run).Cast<JsonElement?>().FirstOrDefault(p => p!.Value.GetProperty("kind").GetString() == "write");
                if (write == null) await Task.Delay(50);
            }
            Expect(write != null, "The writer's proposal never reached the owner.");
            Expect(runs.Get(run).WorktreeBranch == $"rolecrew/{run}/lead", "The branch was not shown before the owner decided.");
            Expect(provider.Tools.SetEquals(["list_files", "read_file", "search", "propose_write"]), "The writer did not get exactly the workspace tools and propose_write.");
            Expect(write!.Value.GetProperty("files").EnumerateArray().Select(x => x.GetString()).SequenceEqual(["src/Sales.cs"]), "The approval names the wrong file.");
            var branch = $"rolecrew/{run}/lead";
            Expect(runs.Get(run).WorktreeBranch == branch, "The run does not show the writer's branch.");
            var journal = new RoleCrew.EventStore.SqliteEventStore(Path.Combine(folder, "events.db"));
            var diffs = journal.Read(run).Where(e => e.Data.Type == "rolecrew.workspace.diff_updated").Select(e => e.Data.Payload).ToArray();
            Expect(diffs.Length == 1 && diffs[0].GetProperty("state").GetString() == "proposed" &&
                diffs[0].GetProperty("files")[0].GetProperty("patch").GetString()!.Contains("+var header = StripBom(reader.ReadLine());"), "The proposal did not record a reviewable diff.");
            runs.Decide(write.Value.GetProperty("approvalId").GetString()!, "approve", null, null, null);
            var committed = "";
            for (var i = 0; i < 200 && !committed.Contains("StripBom"); ++i)
            {
                committed = GitOut(repo, "show", branch + ":src/Sales.cs");
                if (!committed.Contains("StripBom")) await Task.Delay(50);
            }
            Expect(committed.Contains("StripBom"), "The approved change was not committed on the writer's branch.");
            Expect(File.ReadAllText(Path.Combine(repo, "src", "Sales.cs")) == "var header = reader.ReadLine();\n", "The main checkout changed.");
            string State() => journal.Read(run).Where(e => e.Data.Type == "rolecrew.workspace.diff_updated").Last().Data.Payload.GetProperty("state").GetString()!;
            for (var i = 0; i < 200 && State() != "applied"; ++i) await Task.Delay(50);
            Expect(State() == "applied", "The applied state was not recorded.");
        }
        finally { runs.Dispose(); DeleteTree(folder); }
        Console.WriteLine("PASS a writer's proposal waits for approval, then lands as one commit on the run's branch");
    }

    private static void CheckUnifiedDiff()
    {
        var one = UnifiedDiff.Make("before\r\nold\r\nafter\r\n", "before\nnew\nafter\n");
        Expect(one == ("@@ -1,3 +1,3 @@\n before\n-old\n+new\n after", 1, 1), $"CRLF one-line change: {one}");
        Expect(UnifiedDiff.Make("a\r\nb\n", "a\nb\r\n") is { Added: 0, Removed: 0 }, "Only line endings changed.");
        Expect(UnifiedDiff.Make("a\nb", "a\r\nc") is { Added: 1, Removed: 1 }, "An unterminated last line is still a line.");
        Expect(UnifiedDiff.Make("a\nb", "a\nb\nc") is { Added: 2, Removed: 1 }, "Appending terminates the former last line.");
        Expect(UnifiedDiff.Make("a\r\nb", "a\n") is { Added: 0, Removed: 1 }, "Deleting an unterminated row must leave the previous row alone.");
        Expect(UnifiedDiff.Make("", "one\r\ntwo\r\n") is { Added: 2, Removed: 0 }, "New file counts lines, not terminators.");
        Expect(UnifiedDiff.Make("one\r\ntwo\r\n", "") is { Added: 0, Removed: 2 }, "Clearing a file removes both lines.");
        Expect(UnifiedDiff.Make("a\rb\n", "ab\n") is { Added: 1, Removed: 1 }, "A bare CR is data.");
    }

    private static async Task CheckWriteEndings()
    {
        const string lf = "first\nold\nlast\n", crlf = "first\r\nold\r\nlast\r\n";
        foreach (var (mode, before, proposal, expected) in new (string, string?, string, string?)[] {
            ("true", lf, "first\nnew\nlast\n", "first\r\nnew\r\nlast\r\n"),
            ("false", lf, "first\r\nnew\r\nlast\r\n", "first\nnew\nlast\n"),
            ("false", crlf, "first\nnew\nlast\n", "first\r\nnew\r\nlast\r\n"),
            ("false", "first\r\nold\r\nlast\n", "first\nnew\nlast\n", "first\r\nnew\r\nlast\n"),
            ("false", "first\r\nold\r\nlast", "first\nnew\nlast\n", "first\r\nnew\r\nlast"),
            ("true", null, "new\r\n", "new\n"),
            ("true", lf, lf, null)
        })
        {
            var folder = Directory.CreateTempSubdirectory("rolecrew-eol-").FullName;
            try
            {
                var repo = MakeRepository(Path.Combine(folder, "repo"), ("seed.txt", "seed\n"));
                GitOut(repo, "config", "core.autocrlf", mode);
                if (before != null)
                {
                    File.WriteAllText(Path.Combine(repo, "cart.py"), before);
                    GitOut(repo, "add", "cart.py");
                    GitOut(repo, "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false", "commit", "-qm", "Add cart");
                }
                using var provider = new WriterOllama("cart.py", proposal);
                using var runs = new RunService(folder, model => new ModelRuntime(new(model.Provider, model.Model),
                    _ => throw new Exception("Unexpected key."), provider));
                var run = runs.Start("ollama:local", repo, "Update cart.", 32000, 0).RunId;
                var first = runs.Preview(run);
                runs.Approve(first.PreviewId, first.ConsentScope);
                var store = new RoleCrew.EventStore.SqliteEventStore(Path.Combine(folder, "events.db"));
                if (expected == null)
                {
                    await runs.WaitAsync(run).WaitAsync(Patience);
                    Expect(runs.Preview(run).Request.Packet.Contains("This file already has that content.") &&
                        !store.Read(run).Any(e => e.Data.Type == "rolecrew.workspace.diff_updated"), "Refuse an EOL-only proposal before approval.");
                    continue;
                }
                var ask = await NextRuntimeApproval(runs, run);
                var events = store.Read(run);
                var diff = events.Single(e => e.Data.Type == "rolecrew.workspace.diff_updated").Data.Payload.GetProperty("files")[0];
                var root = events.Single(e => e.Data.Type == "rolecrew.workspace.lease_granted").Data.Payload.GetProperty("worktreePath").GetString()!;
                runs.Decide(ask.GetProperty("approvalId").GetString()!, "approve", null, null, null);
                await runs.WaitAsync(run).WaitAsync(Patience);
                var counts = $"{diff.GetProperty("added").GetInt32()}\t{diff.GetProperty("removed").GetInt32()}\tcart.py";
                Expect(GitOut(repo, "diff", "--numstat", "HEAD", runs.Get(run).WorktreeBranch!).Trim() == counts &&
                    counts == $"1\t{(before == null ? 0 : 1)}\tcart.py", $"Approval vs Git (autocrlf={mode}): {counts}");
                Expect(File.ReadAllText(Path.Combine(root, "cart.py")) == expected, $"Wrong approved line endings (autocrlf={mode}).");
            }
            finally { DeleteTree(folder); }
        }
        Console.WriteLine("PASS CRLF, LF, mixed, missing newline, new files and EOL-only proposals against git diff --numstat");
    }

    private static string GitOut(string cwd, params string[] args)
    {
        var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var process = System.Diagnostics.Process.Start(start)!;
        var text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0 ? text : "";
    }
}
