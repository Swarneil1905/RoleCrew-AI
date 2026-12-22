using System.Diagnostics;
using System.Text;
using System.Text.Json;
using RoleCrew.Workspaces;

if (args.Length > 0 && args[0] == "--echo-args")
{
    await File.WriteAllTextAsync(args[1], JsonSerializer.Serialize(args.Skip(2)));
    return;
}
if (args.Length > 0 && args[0] == "--pipe-child")
{
    Console.WriteLine("child keeps inherited output open");
    await Task.Delay(TimeSpan.FromSeconds(60));
    return;
}
if (args.Length > 0 && args[0] == "--noisy-setup")
{
    for (var i = 0; i < 512; i++)
    {
        Console.Write(new string('o', 2048));
        Console.Error.Write(new string('e', 2048));
    }
    Environment.ExitCode = 7;
    return;
}
if (args.Length > 0 && args[0] == "--setup-parent")
{
    var childInfo = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true };
    childInfo.ArgumentList.Add(typeof(WorkspaceManager).Assembly.Location.Replace("RoleCrew.Workspaces.dll", "RoleCrew.Tests.Workspaces.dll"));
    childInfo.ArgumentList.Add("--pipe-child");
    using var child = Process.Start(childInfo)!;
    await File.WriteAllTextAsync(args[1], child.Id.ToString());
    if (args.Length > 2) await Task.Delay(TimeSpan.FromSeconds(60));
    return;
}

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
    using (var cancelled = new CancellationTokenSource())
    {
        cancelled.Cancel();
        try { await manager.RemoveWriterAsync(first, cancelled.Token); throw new Exception("Cancelled cleanup succeeded"); }
        catch (OperationCanceledException) { }
        Check(File.Exists(Path.Combine(first.RootPath, ".git")), "cancel before removal preserves the registered worktree");
    }
    var second = await manager.CreateWriterAsync("writer-b");
    Check(!File.Exists(Path.Combine(first.RootPath, "hook-ran")), "hooks require opt-in");
    await Git(repo, "config", "filter.guard.clean", "exit 89");
    Check(first.RootPath != second.RootPath && Path.IsPathFullyQualified(first.RootPath), "separate absolute roots");
    Check((await Git(repo, "worktree", "list", "--porcelain", "-z")).Contains(first.RootPath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase), "real registered worktree");
    await Throws(() => manager.CreateWriterAsync("writer-a"), "duplicate writer");
    var restarted = new WorkspaceManager(repo, Path.Combine(root, "managed"));
    await Throws(() => restarted.CreateWriterAsync("writer-a"), "restart does not duplicate or adopt existing writer");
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
    // QA-02: a git command past its limit is stopped and named, never waited on forever.
    var patience = WorkspaceManager.GitTimeout;
    WorkspaceManager.GitTimeout = TimeSpan.Zero;
    try { await manager.OpenAdvisorAsync(); throw new Exception("a git command past its limit must stop"); }
    catch (TimeoutException e) { Check(e.Message.Contains("did not finish within") && e.Message.Contains(repo), "git timeout names the command and folder"); }
    finally { WorkspaceManager.GitTimeout = patience; }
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
    var testAssembly = typeof(WorkspaceManager).Assembly.Location.Replace("RoleCrew.Workspaces.dll", "RoleCrew.Tests.Workspaces.dll");
    try
    {
        await manager.RunSetupAsync(second, new SetupCommand("dotnet", [testAssembly, "--noisy-setup"]), true);
        throw new Exception("Expected noisy setup failure");
    }
    catch (InvalidOperationException ex)
    {
        Check(ex.Message.Contains("exit 7") && ex.Message.Length < 66000, "setup output retention is bounded");
    }
    if (OperatingSystem.IsWindows())
    {
        var pidPath = Path.Combine(root, "setup-child.pid");
        var timer = Stopwatch.StartNew();
        for (var launch = 0; launch < 8; launch++)
        {
            timer.Restart();
            await manager.RunSetupAsync(second, new SetupCommand("dotnet", [testAssembly, "--setup-parent", pidPath]), true).WaitAsync(TimeSpan.FromSeconds(10));
            Check(timer.Elapsed < TimeSpan.FromSeconds(10), "fast launcher cannot exit before its job enrollment");
            await ChildExited(pidPath);
            await manager.RunSetupAsync(second, new SetupCommand("cmd.exe", ["/d", "/c", "exit", "0"]), true).WaitAsync(TimeSpan.FromSeconds(10));
        }
        var argumentsPath = Path.Combine(root, "setup arguments.json");
        string[] expectedArguments = ["", "two words", "embedded\"quote", "C:\\trailing\\", "\\\\server path\\folder\\", "emoji \U0001F600", "&|%()"];
        var executable = Environment.ProcessPath!;
        string[] prefix = Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? [testAssembly] : [];
        await manager.RunSetupAsync(second, new SetupCommand(executable, [.. prefix, "--echo-args", argumentsPath, .. expectedArguments]), true);
        Check(JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(argumentsPath))!.SequenceEqual(expectedArguments), "native launch preserves explicit executable and literal argv");
        using var cancelChild = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            await manager.RunSetupAsync(second, new SetupCommand("dotnet", [testAssembly, "--setup-parent", pidPath, "wait"]), true, cancelChild.Token).WaitAsync(TimeSpan.FromSeconds(10));
            throw new Exception("Expected child setup cancellation");
        }
        catch (OperationCanceledException) { }
        await ChildExited(pidPath);
        await manager.RunSetupAsync(second, new SetupCommand("pwsh", ["-NoProfile", "-Command", "exit 0"]), true).WaitAsync(TimeSpan.FromSeconds(10));
    }
    File.Delete(Path.Combine(second.RootPath, "setup.txt"));
    await manager.RemoveWriterAsync(second);
    Check(!Directory.Exists(second.RootPath), "clean worktree removed");
    await Throws(() => manager.RemoveWriterAsync(second), "stale handle");
    var replacement = await manager.CreateWriterAsync("writer-b");
    var foreign = new WorkspaceManager(repo, Path.Combine(root, "other"));
    await Throws(() => foreign.RemoveWriterAsync(replacement), "foreign handle");
    await manager.RemoveWriterAsync(replacement);
    if (OperatingSystem.IsWindows())
    {
        var partial = await manager.CreateWriterAsync("partial-remove");
        using (var locked = new FileStream(Path.Combine(partial.RootPath, "file.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
            await Throws(() => manager.RemoveWriterAsync(partial), "nonzero partial removal");
        await Throws(() => manager.RemoveWriterAsync(partial), "ambiguous remaining files are preserved on retry");
        Check(File.Exists(Path.Combine(partial.RootPath, "file.txt")), "locked file preserved");
        // Simulate the owner resolving only this disposable fixture's remaining files.
        Check(partial.RootPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "fixture removal boundary");
        Directory.Delete(partial.RootPath, true);
        await manager.RemoveWriterAsync(partial);
        var recovered = await manager.CreateWriterAsync("partial-remove");
        await manager.RemoveWriterAsync(recovered);
    }
    Check((await Git(repo, "worktree", "list", "--porcelain", "-z")).Contains(first.RootPath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase), "dirty worktree remains registered");
    // A named branch for the writer, and an approved write that lands as one commit on it.
    var plain = Path.Combine(root, "plain");
    Directory.CreateDirectory(plain);
    await Git(plain, "init");
    await Git(plain, "config", "user.name", "Fixture");
    await Git(plain, "config", "user.email", "fixture@example.invalid");
    await File.WriteAllTextAsync(Path.Combine(plain, "a.txt"), "one\n");
    await Git(plain, "add", ".");
    await Git(plain, "commit", "-m", "initial");
    var branches = new WorkspaceManager(plain, Path.Combine(root, "managed-branches"));
    var branched = await branches.CreateWriterAsync("lead", "rolecrew/run1/lead");
    Check(branched.Branch == "rolecrew/run1/lead" && (await Git(branched.RootPath, "rev-parse", "--abbrev-ref", "HEAD")).Trim() == "rolecrew/run1/lead", "writer worktree is on its named branch");
    var sha = await branches.ApplyWriteAsync(branched, "src/new.txt", "hello\n", "lead: add new.txt");
    Check(await File.ReadAllTextAsync(Path.Combine(branched.RootPath, "src", "new.txt")) == "hello\n", "approved write reaches the worktree");
    Check((await Git(plain, "rev-parse", "rolecrew/run1/lead")).Trim() == sha && (await Git(plain, "log", "-1", "--format=%s", sha)).Trim() == "lead: add new.txt", "approved write is one commit on the writer branch");
    Check(!File.Exists(Path.Combine(plain, "src", "new.txt")), "the main checkout is untouched");
    await Throws(() => branches.ApplyWriteAsync(branched, "src/new.txt", "edit\n", "stale", ValueTuple.Create<string?>("hello\r\n")),
        "the proposal snapshot compares line endings exactly");
    await branches.ApplyWriteAsync(branched, ".gitattributes", "*.cmd text eol=crlf\n*.sh text eol=lf\n", "configure new files");
    foreach (var (name, expected) in new[] { ("new.cmd", "one\r\ntwo\r\n"), ("new.sh", "one\ntwo\n") })
    {
        await branches.ApplyWriteAsync(branched, name, "one\ntwo\r\n", "add script");
        Check(await branches.ReadWriterFileAsync(branched, name) == expected, "new file follows " + name + " attributes");
    }
    await branches.ApplyWriteAsync(branched, ".gitattributes", "mixed.txt -text\n", "preserve mixed endings");
    var mixed = Path.Combine(branched.RootPath, "mixed.txt");
    await File.WriteAllTextAsync(mixed, "old\r\nkeep\nlater\r\ntail\r\n");
    await branches.ApplyWriteAsync(branched, "mixed.txt", "later\nkeep\nlater\nnew\n", "replace around unchanged rows");
    Check(await File.ReadAllTextAsync(mixed) == "later\r\nkeep\nlater\r\nnew\r\n", "a repeated line cannot steal a different row's ending");
    await branches.ApplyWriteAsync(branched, "mixed.txt", "inserted\nlater\nkeep\nlater\nnew\n", "insert before mixed content");
    Check(await File.ReadAllTextAsync(mixed) == "inserted\r\nlater\r\nkeep\nlater\r\nnew\r\n", "a shifted line keeps its ending");
    await File.WriteAllTextAsync(mixed, "head\r\nx\r\ny\nx\ntail\r\n");
    await branches.ApplyWriteAsync(branched, "mixed.txt", "head\nx\ntail\n", "remove two lines");
    Check(await File.ReadAllTextAsync(mixed) == "head\r\nx\r\ntail\r\n", "keep the prefix chosen by the diff when repeated lines straddle a deletion");
    await File.WriteAllTextAsync(mixed, "a\r\nx\nb\r\nold\r\n");
    await branches.ApplyWriteAsync(branched, "mixed.txt", "x\na\nx\nb\nnew\n", "insert a duplicate before an intact block");
    Check(await File.ReadAllTextAsync(mixed) == "x\r\na\r\nx\nb\r\nnew\r\n", "prefer intact blocks over isolated duplicates");
    await File.WriteAllTextAsync(mixed, "a\r\nx\nb\r\nold\r\n");
    await branches.ApplyWriteAsync(branched, "mixed.txt", "x\nb\na\nx\nb\nnew\n", "insert a repeated block before its original");
    Check(await File.ReadAllTextAsync(mixed) == "x\r\nb\r\na\r\nx\nb\r\nnew\r\n", "the inserted pair leaves the longer unchanged block intact");
    var repeated = string.Concat(Enumerable.Repeat("x\r\nx\n", 600));
    await File.WriteAllTextAsync(mixed, "old\r\n" + repeated + "anchor\n" + repeated + "tail\r\n");
    await branches.ApplyWriteAsync(branched, "mixed.txt", "first\n" + LineEndings.Normalize(repeated) + "anchor\n" + LineEndings.Normalize(repeated) + "last\n", "edit around repeated rows");
    Check(await File.ReadAllTextAsync(mixed) == "first\r\n" + repeated + "anchor\n" + repeated + "last\r\n", "large repeated regions retain their endings around a shared line");
    var alternating = string.Concat(Enumerable.Repeat("x\r\ny\nx\ny\r\n", 600));
    await File.WriteAllTextAsync(mixed, "old\r\n" + alternating + "tail\r\n");
    await branches.ApplyWriteAsync(branched, "mixed.txt", "first\ny\n" + LineEndings.Normalize(alternating) + "last\n", "insert one row before alternating blocks");
    Check(await File.ReadAllTextAsync(mixed) == "first\r\ny\r\n" + alternating + "last\r\n", "an inserted duplicate does not shift the alternating endings");
    await File.WriteAllTextAsync(mixed, "a\r\nb\nc");
    await branches.ApplyWriteAsync(branched, "mixed.txt", "A\nb\n", "edit first line and remove last");
    Check(await File.ReadAllTextAsync(mixed) == "A\r\nb\n", "removing an unterminated tail retains the previous line break even after another edit");
    foreach (var bad in new[] { "../out.txt", "/abs.txt", "C:/abs.txt", "a\\b.txt", ".git/config", "src/../x.txt" })
        await Throws(() => branches.ApplyWriteAsync(branched, bad, "x", "bad"), "write path " + bad);
    Check(await branches.ReadWriterFileAsync(branched, "newdir/deeper/x.txt") == null, "a file in a directory that does not exist yet reads as missing");
    await Throws(() => branches.ApplyWriteAsync(branched, "src/new.txt", "other\n", "stale", ValueTuple.Create<string?>("not what is on disk")), "write over text the owner never saw");
    await branches.RemoveWriterAsync(branched);
    Check(!Directory.Exists(branched.RootPath) && (await Git(plain, "branch", "--list", "rolecrew/run1/lead")).Contains("rolecrew/run1/lead"), "cleanup removes the worktree and keeps the branch");
    var resumed = await branches.CreateWriterAsync("lead", "rolecrew/run1/lead");
    Check((await File.ReadAllTextAsync(Path.Combine(resumed.RootPath, "src", "new.txt"))).ReplaceLineEndings("\n") == "hello\n", "a resumed writer gets its branch back with its commits");
    await branches.RemoveWriterAsync(resumed);

    // QA-10: a plain folder runs on a private git copy; Accept copies the writers' files back and keeps a backup of each one replaced.
    var folder = Path.Combine(root, "resume folder");
    Directory.CreateDirectory(Path.Combine(folder, "notes"));
    await File.WriteAllTextAsync(Path.Combine(folder, "resume.txt"), "Analyst, 2019 to 2024\r\n");
    await File.WriteAllTextAsync(Path.Combine(folder, "notes", "todo.txt"), "call back\n");
    await File.WriteAllTextAsync(Path.Combine(folder, "keep.txt"), "untouched\n");
    Directory.CreateDirectory(Path.Combine(folder, ".git-not"));
    var copy = await PlainFolderCopy.CreateAsync(folder, Path.Combine(root, "profile", "copies", "run7"));
    Check(Path.GetFileName(copy) == "repo" && Directory.Exists(Path.Combine(copy, ".git")), "the copy is a git repository under the profile");
    Check(!Directory.Exists(Path.Combine(folder, ".git")), "the real folder never becomes a repository");
    var copyAdvisor = await new WorkspaceManager(copy, Path.Combine(root, "copy-managed")).OpenAdvisorAsync();
    var copied = await copyAdvisor.ReadFileAsync("resume.txt");
    var real = await File.ReadAllBytesAsync(Path.Combine(folder, "resume.txt"));
    Check(copied.SequenceEqual(real), "the copy keeps the exact bytes, line endings included");
    var copies = new WorkspaceManager(copy, Path.Combine(root, "copy-managed"));
    var writer = await copies.CreateWriterAsync("writer", "rolecrew/run7/writer");
    await copies.ApplyWriteAsync(writer, "resume.txt", "Senior analyst, 2019 to 2024\n", "writer: update resume.txt");
    await copies.ApplyWriteAsync(writer, "notes/todo.txt", "call back\nsend portfolio\n", "writer: update notes/todo.txt");
    await copies.ApplyWriteAsync(writer, "cover.txt", "Dear team,\n", "writer: add cover.txt");
    await copies.RemoveWriterAsync(writer);
    Check(await File.ReadAllTextAsync(Path.Combine(folder, "resume.txt")) == "Analyst, 2019 to 2024\r\n", "nothing reaches the real folder before Accept");
    // The owner edits one file in the real folder while the run is going; Accept must not overwrite that edit.
    await File.WriteAllTextAsync(Path.Combine(folder, "notes", "todo.txt"), "call back today\n");
    var backups = Path.Combine(root, "profile", "backups", "run7");
    const string writerBranch = "rolecrew/run7/writer";
    var applied = await PlainFolderCopy.ApplyAsync(folder, copy, "rolecrew/run7/", backups,
        approved: new HashSet<(string, string)> { (writerBranch, OperatingSystem.IsWindows() ? "RESUME.TXT" : "resume.txt"),
            (writerBranch, "notes/todo.txt"), (writerBranch, "cover.txt") });
    Check(applied.Copied.SequenceEqual(["cover.txt", "resume.txt"]) && applied.Skipped.SequenceEqual(["notes/todo.txt"]), "copies changed files, skips one edited outside the run");
    Check(await File.ReadAllTextAsync(Path.Combine(folder, "resume.txt")) == "Senior analyst, 2019 to 2024\r\n", "Accept keeps CRLF in the real folder");
    Check(await File.ReadAllTextAsync(Path.Combine(folder, "cover.txt")) == "Dear team,\n", "a new file is created in the real folder");
    Check(await File.ReadAllTextAsync(Path.Combine(backups, "resume.txt")) == "Analyst, 2019 to 2024\r\n", "the replaced file is backed up with its exact bytes");
    Check(!File.Exists(Path.Combine(backups, "cover.txt")), "a new file has nothing to back up");
    Check(await File.ReadAllTextAsync(Path.Combine(folder, "notes", "todo.txt")) == "call back today\n", "an outside edit is never overwritten");
    Check(await File.ReadAllTextAsync(Path.Combine(folder, "keep.txt")) == "untouched\n", "unchanged files stay as they are");
    var again = await PlainFolderCopy.ApplyAsync(folder, copy, "rolecrew/run7/", backups);
    Check(again.Copied.Count == 0 && again.Skipped.Count == 3, "applying twice never overwrites the first result");
    var empty = await PlainFolderCopy.ApplyAsync(folder, copy, "rolecrew/none/", backups);
    Check(empty.Copied.Count == 0 && empty.Skipped.Count == 0, "a run with no writer branch copies nothing");
    var firstWriter = await copies.CreateWriterAsync("first", "rolecrew/run9/first");
    var secondWriter = await copies.CreateWriterAsync("second", "rolecrew/run9/second");
    await copies.ApplyWriteAsync(firstWriter, "same.txt", "first", "first draft");
    await copies.ApplyWriteAsync(secondWriter, "same.txt", "second", "second draft");
    await copies.ApplyWriteAsync(firstWriter, "linked/new.txt", "new", "new file");
    await copies.ApplyWriteAsync(firstWriter, "extra.txt", "extra", "unrecorded file");
    await copies.RemoveWriterAsync(firstWriter);
    await copies.RemoveWriterAsync(secondWriter);
    var outside = Directory.CreateDirectory(Path.Combine(root, "outside")).FullName;
    var link = Path.Combine(folder, "linked");
    if (OperatingSystem.IsWindows())
    {
        var junction = new ProcessStartInfo("pwsh") { UseShellExecute = false, CreateNoWindow = true };
        junction.Environment["RC_LINK"] = link;
        junction.Environment["RC_TARGET"] = outside;
        junction.ArgumentList.Add("-NoProfile");
        junction.ArgumentList.Add("-Command");
        junction.ArgumentList.Add("New-Item -ItemType Junction -Path $env:RC_LINK -Target $env:RC_TARGET -ErrorAction Stop | Out-Null");
        using var process = Process.Start(junction)!;
        await process.WaitForExitAsync();
        Check(process.ExitCode == 0, "created a temporary junction");
    }
    else Directory.CreateSymbolicLink(link, outside);
    PlainFolderCopy.ApplyResult conflicts;
    try
    {
        conflicts = await PlainFolderCopy.ApplyAsync(folder, copy, "rolecrew/run9/", backups,
            approved: new HashSet<(string, string)> { ("rolecrew/run9/first", "same.txt"), ("rolecrew/run9/second", "same.txt"),
                ("rolecrew/run9/first", "linked/new.txt"), ("rolecrew/run9/second", "extra.txt") });
    }
    finally { Directory.Delete(link); }
    Check(conflicts.Copied.Count == 0 && conflicts.Skipped.Order().SequenceEqual(["linked/new.txt", "same.txt"])
        && !File.Exists(Path.Combine(outside, "new.txt")) && !File.Exists(Path.Combine(folder, "same.txt"))
        && !File.Exists(Path.Combine(folder, "extra.txt")), "skip parent links, conflicting writers and files from the wrong branch");
    var big = Path.Combine(root, "big");
    Directory.CreateDirectory(big);
    for (var i = 0; i <= PlainFolderCopy.MaxFiles; i++) await File.WriteAllTextAsync(Path.Combine(big, $"f{i}.txt"), "x");
    await Throws(() => PlainFolderCopy.CreateAsync(big, Path.Combine(root, "profile", "copies", "run8")), "a folder over the file limit");
    Check(!Directory.Exists(Path.Combine(root, "profile", "copies", "run8")), "a refused copy leaves nothing behind");
    Console.WriteLine("Workspace checks passed.");
}
finally
{
    // Only this disposable fixture tree is removed; never operate on the user's repository.
    foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
    Directory.Delete(root, true);
}

static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
static async Task ChildExited(string pidPath)
{
    try
    {
        using var child = Process.GetProcessById(int.Parse(await File.ReadAllTextAsync(pidPath)));
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }
    catch (ArgumentException) { }
}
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
