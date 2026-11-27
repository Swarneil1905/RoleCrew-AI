using System.Diagnostics;
using System.Text;
using RoleCrew.Workspaces;

var root = Path.Combine(Path.GetTempPath(), "rcw-" + Guid.NewGuid().ToString("N")[..12]);
Directory.CreateDirectory(root);
try
{
    var repo = Path.Combine(root, "repo with spaces");
    Directory.CreateDirectory(repo);
    await Git(repo, "init");
    await Git(repo, "config", "user.name", "Fixture");
    await Git(repo, "config", "user.email", "fixture@example.invalid");
    await Git(repo, "config", "core.longpaths", "true");
    await Git(repo, "config", "core.autocrlf", "false");
    await File.WriteAllTextAsync(Path.Combine(repo, "file.txt"), "committed");
    await File.WriteAllTextAsync(Path.Combine(repo, ".gitignore"), ".env\n");
    await File.WriteAllTextAsync(Path.Combine(repo, ".gitattributes"), "*.txt filter=guard\n");
    await File.WriteAllBytesAsync(Path.Combine(repo, "bytes.bin"), [0, 255, 1, 13, 10]);
    await Git(repo, "add", ".");
    var linkSource = Path.Combine(root, "link-text");
    await File.WriteAllTextAsync(linkSource, "../outside.txt");
    var linkBlob = (await Git(repo, "hash-object", "-w", "--", linkSource)).Trim();
    await Git(repo, "update-index", "--add", "--cacheinfo", $"120000,{linkBlob},link");
    await Git(repo, "commit", "-m", "initial");
    await File.WriteAllTextAsync(Path.Combine(repo, ".git", "hooks", "post-checkout"), "#!/bin/sh\necho unexpected > hook-ran\n");
    await Git(repo, "config", "filter.guard.smudge", "exit 89");
    await Git(repo, "config", "filter.guard.required", "true");
    var manager = new WorkspaceManager(repo, Path.Combine(root, "managed"));
    var first = await manager.CreateWriterAsync("writer-a");
    var second = await manager.CreateWriterAsync("writer-b");
    Check(!File.Exists(Path.Combine(first.RootPath, "hook-ran")), "hooks require opt-in");
    await Git(repo, "config", "filter.guard.clean", "exit 89");
    Check(first.RootPath != second.RootPath && Path.IsPathFullyQualified(first.RootPath), "separate absolute roots");
    Check((await Git(repo, "worktree", "list", "--porcelain", "-z")).Contains(first.RootPath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase), "real registered worktree");
    await Throws(() => manager.CreateWriterAsync("writer-a"), "duplicate writer");
    await File.WriteAllTextAsync(Path.Combine(first.RootPath, "file.txt"), "writer change");
    Check(await File.ReadAllTextAsync(Path.Combine(second.RootPath, "file.txt")) == "committed", "writer isolation");
    await Throws(() => manager.RemoveWriterAsync(first), "dirty cleanup");
    var advisor = await manager.OpenAdvisorAsync();
    Check((await advisor.ReadFileAsync("bytes.bin")).SequenceEqual(new byte[] { 0, 255, 1, 13, 10 }), "advisor exact binary bytes");
    Check(Encoding.UTF8.GetString(await advisor.ReadFileAsync("link")) == "../outside.txt", "advisor never follows symlink blobs");
    Check(Encoding.UTF8.GetString(await advisor.ReadFileAsync("file.txt")) == "committed", "advisor committed content");
    await Throws(() => advisor.ReadFileAsync("../file.txt"), "advisor traversal");
    await Throws(() => advisor.ReadFileAsync(":(glob)*"), "advisor literal paths");
    Check(typeof(IAdvisorWorkspace).GetMethods().All(m => m.Name == "ReadFileAsync" || m.Name == "ListFilesAsync"), "advisor capability exposes reads only");
    await Git(repo, "config", "--remove-section", "filter.guard");
    await File.WriteAllTextAsync(Path.Combine(repo, "file.txt"), "later commit");
    await Git(repo, "add", ".");
    await Git(repo, "commit", "-m", "later");
    Check(Encoding.UTF8.GetString(await advisor.ReadFileAsync("file.txt")) == "committed", "advisor immutable revision");
    Check((await advisor.ListFilesAsync()).Contains("file.txt"), "advisor listing");
    await File.WriteAllTextAsync(Path.Combine(first.RootPath, "file.txt"), "committed");
    await Git(first.RootPath, "update-index", "--assume-unchanged", "file.txt");
    await File.WriteAllTextAsync(Path.Combine(first.RootPath, "file.txt"), "hidden edit");
    await Throws(() => manager.RemoveWriterAsync(first), "hidden index edits");
    await Git(first.RootPath, "update-index", "--no-assume-unchanged", "file.txt");
    await File.WriteAllTextAsync(Path.Combine(first.RootPath, "file.txt"), "committed");
    await File.WriteAllTextAsync(Path.Combine(first.RootPath, ".env"), "secret");
    await Throws(() => manager.RemoveWriterAsync(first), "ignored data cleanup");
    File.Delete(Path.Combine(first.RootPath, ".env"));
    await File.WriteAllTextAsync(Path.Combine(first.RootPath, "new.txt"), "new");
    await Throws(() => manager.RemoveWriterAsync(first), "untracked data cleanup");
    await Git(first.RootPath, "add", "new.txt");
    await Git(first.RootPath, "commit", "-m", "writer commit");
    await Throws(() => manager.RemoveWriterAsync(first), "unmerged commit cleanup");
    var setup = new SetupCommand("pwsh", ["-NoProfile", "-Command", "Set-Content -LiteralPath setup.txt -Value ready"]);
    await Throws(() => manager.RunSetupAsync(second, setup, ownerApproved: false), "setup requires owner consent");
    Check(!File.Exists(Path.Combine(second.RootPath, "setup.txt")), "no setup before consent");
    await manager.RunSetupAsync(second, setup, ownerApproved: true);
    Check(File.Exists(Path.Combine(second.RootPath, "setup.txt")), "setup cwd");
    await Throws(() => manager.RunSetupAsync(second, new SetupCommand("pwsh", ["-NoProfile", "-Command", "exit 7"]), true), "setup failure");
    Check(File.Exists(Path.Combine(second.RootPath, "setup.txt")), "setup failure preserves data");
    using (var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
    {
        try
        {
            await manager.RunSetupAsync(second, new SetupCommand("pwsh", ["-NoProfile", "-Command", "Start-Sleep -Seconds 60"]), true, cancel.Token);
            throw new Exception("Expected setup cancellation");
        }
        catch (OperationCanceledException) { }
    }
    Check(File.Exists(Path.Combine(second.RootPath, "setup.txt")), "cancellation preserves worktree");
    File.Delete(Path.Combine(second.RootPath, "setup.txt"));
    await manager.RemoveWriterAsync(second);
    Check(!Directory.Exists(second.RootPath), "clean worktree removed");
    await Throws(() => manager.RemoveWriterAsync(second), "stale handle");
    var replacement = await manager.CreateWriterAsync("writer-b");
    var foreign = new WorkspaceManager(repo, Path.Combine(root, "other"));
    await Throws(() => foreign.RemoveWriterAsync(replacement), "foreign handle");
    await manager.RemoveWriterAsync(replacement);
    Check((await Git(repo, "worktree", "list", "--porcelain", "-z")).Contains(first.RootPath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase), "dirty worktree remains registered");
    Console.WriteLine("Workspace checks passed.");
}
finally
{
    // Only this disposable fixture tree is removed; never operate on the user's repository.
    foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
    Directory.Delete(root, true);
}

static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
static async Task Throws(Func<Task> action, string message)
{
    try { await action(); } catch (InvalidOperationException) { return; } catch (ArgumentException) { return; } catch (FileNotFoundException) { return; }
    throw new Exception("Expected rejection: " + message);
}
static async Task<string> Git(string cwd, params string[] args)
{
    var info = new ProcessStartInfo("git") { WorkingDirectory = cwd, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
    foreach (var arg in args) info.ArgumentList.Add(arg);
    using var process = Process.Start(info)!;
    var output = process.StandardOutput.ReadToEndAsync();
    var error = process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync();
    if (process.ExitCode != 0) throw new Exception(await error);
    return await output;
}

