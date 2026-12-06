using System.Net;
using System.Text;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private sealed class WriterOllama : HttpMessageHandler
    {
        internal HashSet<string> Tools { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            if (body.RootElement.TryGetProperty("tools", out var offered))
                foreach (var tool in offered.EnumerateArray()) Tools.Add(tool.GetProperty("function").GetProperty("name").GetString()!);
            var reply = new { model = "local-lead", done = true, prompt_eval_count = 3, eval_count = 2, message = new { content = "", tool_calls = new[] { new { function = new {
                name = "propose_write", arguments = new { path = "src/Sales.cs", content = "var header = StripBom(reader.ReadLine());\n" } } } } } };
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
