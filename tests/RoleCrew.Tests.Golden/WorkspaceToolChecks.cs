using System.Diagnostics;
using System.Text.Json;
using RoleCrew.Engine;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    // A throwaway git repository with one committed file per entry.
    internal static string MakeRepository(string folder, params (string Path, string Text)[] files)
    {
        Directory.CreateDirectory(folder);
        void Git(params string[] args)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { "-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false" }.Concat(args)) start.ArgumentList.Add(a);
            using var process = Process.Start(start)!;
            process.WaitForExit();
            if (process.ExitCode != 0) throw new Exception("git " + string.Join(' ', args) + " failed: " + process.StandardError.ReadToEnd());
        }
        Git("init", "-q");
        foreach (var (path, text) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, path))!);
            File.WriteAllText(Path.Combine(folder, path), text);
        }
        Git("add", "-A");
        Git("commit", "-q", "-m", "seed");
        return folder;
    }

    // Git objects are read-only; clear the flag before deleting.
    internal static void DeleteTree(string folder)
    {
        foreach (var f in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)) f.Attributes = FileAttributes.Normal;
        Directory.Delete(folder, true);
    }

    private static async Task WorkspaceToolChecks()
    {
        var folder = Path.Combine(Path.GetTempPath(), "rolecrew-ws-" + Guid.NewGuid().ToString("N"));
        try
        {
            MakeRepository(folder, ("src/Sales.cs", "var header = reader.ReadLine();\nneedle here\n"), ("README.md", "# Sales\n"));
            File.WriteAllText(Path.Combine(folder, "src", "Sales.cs"), "uncommitted edit\n");
            Expect(WorkspaceTools.For("rolecrew:text-only") == null, "A text-only run got file tools.");
            Expect(WorkspaceTools.For(Path.Combine(folder, "missing")) == null, "A folder that is not a repository got tools.");
            var tools = WorkspaceTools.For(folder) ?? throw new Exception("A git workspace got no tools.");
            JsonElement Args(object value) => JsonSerializer.SerializeToElement(value);
            Expect(WorkspaceTools.Definitions.Select(d => d.Name).SequenceEqual(["list_files", "read_file", "search"]), "Unexpected workspace tools.");
            var listing = await tools.InvokeAsync("list_files", Args(new { }), default);
            Expect(listing.Contains("src/Sales.cs") && listing.Contains("README.md"), "list_files missed committed files.");
            Expect((await tools.InvokeAsync("read_file", Args(new { path = "src/Sales.cs" }), default)).Contains("needle here"),
                "read_file must read the committed snapshot, not the working tree.");
            Expect((await tools.InvokeAsync("search", Args(new { query = "NEEDLE" }), default)) == "src/Sales.cs:2: needle here", "search missed a match.");
            var revision = GitOut(folder, "rev-parse", "HEAD").Trim();
            GitOut(folder, "add", "src/Sales.cs");
            GitOut(folder, "-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false", "commit", "-qm", "second");
            Expect(GitOut(folder, "rev-parse", "HEAD").Trim() != revision, "Expected a second commit.");
            var pinned = WorkspaceTools.For(folder, revision)!;
            Expect((await pinned.InvokeAsync("read_file", Args(new { path = "src/Sales.cs" }), default)).Contains("needle here"),
                "A specified revision must not read the current HEAD.");
            foreach (var path in new[] { "../outside.txt", "/etc/passwd", "C:/Windows/win.ini", "src\\Sales.cs", "src/../README.md", "missing.txt" })
            {
                try { await tools.InvokeAsync("read_file", Args(new { path }), default); throw new Exception("Read outside the workspace: " + path); }
                catch (FormatException) { }
            }
            try { await tools.InvokeAsync("write_file", Args(new { }), default); throw new Exception("An unknown tool ran."); }
            catch (FormatException) { }
            // QA-10: a plain folder starts a run on a private git copy under the profile; the folder itself is left alone.
            var plain = Directory.CreateDirectory(Path.Combine(folder, "plain")).FullName;
            File.WriteAllText(Path.Combine(plain, "notes.txt"), "draft\r\n");
            using (var runs = new RunService(folder, _ => throw new Exception("No model runs here.")))
            {
                var run = runs.Start("ollama:default", plain, "Fix it.", 32000, 0).RunId;
                var created = new RoleCrew.EventStore.SqliteEventStore(Path.Combine(folder, "events.db")).Read(run)[0].Data.Payload;
                var copy = created.GetProperty("plainCopy").GetString()!;
                Expect(created.GetProperty("workspace").GetString() == plain && copy.StartsWith(Path.Combine(folder, "copies"), StringComparison.Ordinal),
                    "A plain-folder run must record the folder and its private copy under the profile.");
                Expect(!Directory.Exists(Path.Combine(plain, ".git")), "The plain folder itself must never become a repository.");
                var copyTools = WorkspaceTools.For(copy) ?? throw new Exception("The private copy got no workspace tools.");
                Expect(await copyTools.InvokeAsync("read_file", Args(new { path = "notes.txt" }), default) == "draft\r\n", "The copy must hold the folder's exact text.");
            }
            using (var runs = new RunService(folder, _ => throw new Exception("No model runs here.")))
            {
                var repoRun = runs.Start("ollama:default", folder, "Fix it.", 32000, 0).RunId;
                var created = new RoleCrew.EventStore.SqliteEventStore(Path.Combine(folder, "events.db")).Read(repoRun)[0].Data.Payload;
                Expect(!created.TryGetProperty("plainCopy", out _), "A run on a repository must not record a copy.");
                // QA-12: a Single agent with files to work on can propose changes, and is told how.
                var lead = created.GetProperty("lead");
                Expect(lead.GetProperty("writes").GetBoolean() && lead.GetProperty("instructions").GetString()!.Contains("propose_write"),
                    "A Single agent on a repository must be able to propose changes.");
                Expect(runs.Preview(repoRun).Request.Packet.Contains("call propose_write"), "The Single agent's instructions must reach the model.");
                var nowhere = runs.Start("ollama:default", Path.Combine(folder, "missing"), "Fix it.", 32000, 0).RunId;
                var bare = new RoleCrew.EventStore.SqliteEventStore(Path.Combine(folder, "events.db")).Read(nowhere)[0].Data.Payload.GetProperty("lead");
                Expect(!bare.GetProperty("writes").GetBoolean() && runs.Preview(nowhere).Request.Packet == "Fix it.",
                    "A Single agent with no files keeps the plain goal as its instruction.");
            }
            // The sentence a plain-folder run ends with on Accept says what was copied, where the backups are and what was left alone.
            Expect(RunService.AcceptedText(new([], [], "b"), "C:\\cv") == "You accepted the result. The crew changed no files.", "Accept with no changes");
            Expect(RunService.AcceptedText(new(["cv.txt"], ["notes.txt"], Path.Combine(folder, "missing-backups")), "C:\\cv") ==
                "You accepted the result. Copied 1 file into C:\\cv. Skipped notes.txt. Check for edits in the folder, conflicting changes or linked folders.",
                "Accept text names the copied and skipped files.");
        }
        finally { DeleteTree(folder); }
        Console.WriteLine("PASS workspace tools read the committed snapshot and refuse paths outside it");
    }
}
