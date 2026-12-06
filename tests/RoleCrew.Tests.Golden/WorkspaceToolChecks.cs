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
            Expect(WorkspaceTools.For(Path.Combine(folder, "missing")) == null, "A folder that is not a repository got tools.");
            var tools = WorkspaceTools.For(folder) ?? throw new Exception("A git workspace got no tools.");
            JsonElement Args(object value) => JsonSerializer.SerializeToElement(value);
            Expect(WorkspaceTools.Definitions.Select(d => d.Name).SequenceEqual(["list_files", "read_file", "search"]), "Unexpected workspace tools.");
            var listing = await tools.InvokeAsync("list_files", Args(new { }), default);
            Expect(listing.Contains("src/Sales.cs") && listing.Contains("README.md"), "list_files missed committed files.");
            Expect((await tools.InvokeAsync("read_file", Args(new { path = "src/Sales.cs" }), default)).Contains("needle here"),
                "read_file must read the committed snapshot, not the working tree.");
            Expect((await tools.InvokeAsync("search", Args(new { query = "NEEDLE" }), default)) == "src/Sales.cs:2: needle here", "search missed a match.");
            foreach (var path in new[] { "../outside.txt", "/etc/passwd", "C:/Windows/win.ini", "src\\Sales.cs", "src/../README.md", "missing.txt" })
            {
                try { await tools.InvokeAsync("read_file", Args(new { path }), default); throw new Exception("Read outside the workspace: " + path); }
                catch (FormatException) { }
            }
            try { await tools.InvokeAsync("write_file", Args(new { }), default); throw new Exception("An unknown tool ran."); }
            catch (FormatException) { }
            var plain = Directory.CreateDirectory(Path.Combine(folder, "plain")).FullName;
            using var runs = new RunService(folder, _ => throw new Exception("No model runs here."));
            try { runs.Start("ollama:default", plain, "Fix it.", 32000, 0); throw new Exception("A run started in a folder that is not a git repository."); }
            catch (ArgumentException e) { Expect(e.Message == "Choose a folder that is a git repository.", "The refusal must say what to do."); }
        }
        finally { DeleteTree(folder); }
        Console.WriteLine("PASS workspace tools read the committed snapshot and refuse paths outside it");
    }
}
