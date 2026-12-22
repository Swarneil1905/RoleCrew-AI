using System.Diagnostics;
using System.Text;
using System.Security.Cryptography;

namespace RoleCrew.Workspaces;

public sealed class WriterWorkspace
{
    internal WriterWorkspace(string agentId, string rootPath, string revision, string gitMarker, string? branch = null)
        => (AgentId, RootPath, Revision, GitMarker, Branch) = (agentId, rootPath, revision, gitMarker, branch);
    public string AgentId { get; }
    public string? Branch { get; }
    public string RootPath { get; }
    internal string Revision { get; set; }
    internal string GitMarker { get; }
    internal bool RemovalAttempted { get; set; }
}

public sealed record SetupCommand(string Executable, IReadOnlyList<string> Arguments);

/// <summary>A committed snapshot capability. No filesystem path, shell, or write operations.</summary>
public interface IAdvisorWorkspace
{
    Task<IReadOnlyList<string>> ListFilesAsync(CancellationToken ct = default);
    Task<byte[]> ReadFileAsync(string repositoryRelativePath, CancellationToken ct = default);
}

/// <summary>Core-owned workspaces. Stop the writer before removal; this is not a process sandbox.</summary>
public sealed class WorkspaceManager
{
    /// <summary>The longest a single git command may run. A worktree checkout of a large repository is the slowest call.</summary>
    public static TimeSpan GitTimeout { get; set; } = TimeSpan.FromSeconds(60);

    private readonly string repository;
    private readonly string root;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, WriterWorkspace> writers = new(StringComparer.Ordinal);

    public WorkspaceManager(string repositoryPath, string managedRoot)
    {
        repository = Path.GetFullPath(repositoryPath);
        root = Path.GetFullPath(managedRoot);
        if (!Directory.Exists(repository)) throw new DirectoryNotFoundException(repository);
    }

    /// <summary>With a branch name the worktree starts on that new branch, so approved work is kept when the worktree is removed.</summary>
    public async Task<WriterWorkspace> CreateWriterAsync(string agentId, string? branch = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
        await gate.WaitAsync(ct);
        try
        {
            if (writers.ContainsKey(agentId)) throw new InvalidOperationException("Writer already owns a worktree.");
            var revision = (await GitText(repository, ct, "rev-parse", "--verify", "HEAD^{commit}")).Trim();
            Directory.CreateDirectory(root);
            RejectLinks(root);
            var path = Path.Combine(root, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(agentId)))[..32]);
            if (Path.Exists(path)) throw new InvalidOperationException("This writer's directory already exists; preserve it and resolve the previous workspace before retrying.");
            // Finish Git's registration and record the handle once checkout begins.
            ct.ThrowIfCancellationRequested();
            if (branch == null) await GitText(repository, CancellationToken.None, "worktree", "add", "--detach", "--", path, revision);
            else if ((await GitText(repository, ct, "branch", "--list", branch)).Trim().Length > 0)
            {
                // A resumed run keeps its branch; check it out again at its tip.
                revision = (await GitText(repository, ct, "rev-parse", "--verify", branch + "^{commit}")).Trim();
                await GitText(repository, CancellationToken.None, "worktree", "add", "--", path, branch);
            }
            else await GitText(repository, CancellationToken.None, "worktree", "add", "-b", branch, "--", path, revision);
            var workspace = new WriterWorkspace(agentId, path, revision, await File.ReadAllTextAsync(Path.Combine(path, ".git")), branch);
            writers.Add(agentId, workspace);
            return workspace;
        }
        finally { gate.Release(); }
    }

    public async Task RemoveWriterAsync(WriterWorkspace workspace, CancellationToken ct = default)
    {
        await gate.WaitAsync(ct);
        try
        {
            ValidateOwnership(workspace);
            if (workspace.RemovalAttempted && !Path.Exists(workspace.RootPath))
            {
                // A failed remove can delete the directory but leave its registration. Retry only that registration.
                var registrations = await GitText(repository, ct, "worktree", "list", "--porcelain", "-z");
                if (registrations.Split('\0').Any(line => line.Equals("worktree " + workspace.RootPath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)))
                {
                    ct.ThrowIfCancellationRequested();
                    await GitText(repository, CancellationToken.None, "worktree", "remove", "--", workspace.RootPath);
                }
                writers.Remove(workspace.AgentId);
                return;
            }
            Validate(workspace);
            var tracked = await GitText(workspace.RootPath, ct, "ls-files", "-v", "-z");
            if (tracked.Split('\0', StringSplitOptions.RemoveEmptyEntries).Any(entry => !entry.StartsWith("H ", StringComparison.Ordinal)))
                throw new InvalidOperationException("Worktree has hidden index entries; clear assume-unchanged or sparse-checkout settings before cleanup.");
            var status = await GitText(workspace.RootPath, ct, "status", "--porcelain=v1", "--untracked-files=all", "--ignored=matching");
            if (status.Length != 0) throw new InvalidOperationException("Worktree contains edits or local files; preserve or remove them before cleanup.");
            var tip = (await GitText(workspace.RootPath, ct, "rev-parse", "HEAD")).Trim();
            if (tip != workspace.Revision) throw new InvalidOperationException("Worktree has moved to another commit; preserve it before cleanup.");
            ct.ThrowIfCancellationRequested();
            workspace.RemovalAttempted = true;
            // Git removes both the directory and its registration; finish both before releasing ownership.
            await GitText(repository, CancellationToken.None, "worktree", "remove", "--", workspace.RootPath);
            writers.Remove(workspace.AgentId);
        }
        finally { gate.Release(); }
    }

    /// <summary>Invoke only after the owner approves this exact executable and arguments.</summary>
    public async Task RunSetupAsync(WriterWorkspace workspace, SetupCommand command, bool ownerApproved, CancellationToken ct = default)
    {
        if (!ownerApproved) throw new InvalidOperationException("The owner must approve the repository setup command.");
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Executable);
        var arguments = command.Arguments.ToArray();
        await gate.WaitAsync(ct);
        try
        {
            Validate(workspace);
            await Run(command.Executable, arguments, workspace.RootPath, ct);
        }
        finally { gate.Release(); }
    }

    /// <summary>Writes one approved file into the writer's worktree and commits it. Returns the commit id.</summary>
    public async Task<string> ApplyWriteAsync(WriterWorkspace workspace, string repositoryRelativePath, string content, string message, ValueTuple<string?>? expected = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        RequireLiteralPath(repositoryRelativePath);
        if (repositoryRelativePath.Split('/').Any(part => part.Equals(".git", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Changes inside .git are not allowed.", nameof(repositoryRelativePath));
        await gate.WaitAsync(ct);
        try
        {
            Validate(workspace);
            var target = Path.GetFullPath(Path.Combine(workspace.RootPath, repositoryRelativePath));
            if (!target.StartsWith(Path.GetFullPath(workspace.RootPath) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new ArgumentException("Use a path inside the workspace.", nameof(repositoryRelativePath));
            RejectLinks(NearestExisting(target));
            if (File.Exists(target) && (File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("This file is a link; propose a change to a regular file.");
            // The owner approved a diff against this text; refuse to overwrite anything else.
            var original = File.Exists(target) ? await File.ReadAllTextAsync(target, ct) : null;
            if (expected is { } want && original != want.Item1)
                throw new InvalidOperationException("The file changed since the proposal. Propose it again.");
            // Ask Git for the effective path attribute, independently of the user's autocrlf setting.
            var crlf = original == null && (await GitText(workspace.RootPath, ct, "check-attr", "-z", "eol", "--", repositoryRelativePath))
                .EndsWith("\0crlf\0", StringComparison.Ordinal);
            content = LineEndings.ForWrite(original, content, crlf);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllTextAsync(target, content, new UTF8Encoding(false), ct);
            await GitText(workspace.RootPath, ct, "--literal-pathspecs", "add", "--", repositoryRelativePath);
            await GitText(workspace.RootPath, ct, "-c", "user.name=RoleCrew", "-c", "user.email=rolecrew@localhost", "-c", "commit.gpgsign=false",
                "commit", "-q", "-m", message);
            // The manager's own commit is the new expected tip; anything else moving HEAD still blocks cleanup.
            return workspace.Revision = (await GitText(workspace.RootPath, ct, "rev-parse", "HEAD")).Trim();
        }
        finally { gate.Release(); }
    }

    /// <summary>The writer's current copy of a file, or null when it does not exist yet.</summary>
    public async Task<string?> ReadWriterFileAsync(WriterWorkspace workspace, string repositoryRelativePath, CancellationToken ct = default)
    {
        RequireLiteralPath(repositoryRelativePath);
        await gate.WaitAsync(ct);
        try
        {
            Validate(workspace);
            var target = Path.Combine(workspace.RootPath, repositoryRelativePath);
            RejectLinks(NearestExisting(target));
            if (!File.Exists(target)) return null;
            if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("This file is a link; propose a change to a regular file.");
            var text = await File.ReadAllTextAsync(target, ct);
            if (text.Length > 256 * 1024 || text.Contains(' ')) throw new InvalidOperationException("This file is too large or not text.");
            return text;
        }
        finally { gate.Release(); }
    }

    private static void RequireLiteralPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (path.Contains('\\') || path.Contains('\0') || path.StartsWith('/') || path.Contains(':') ||
            path.Split('/').Any(p => p is "" or "." or ".."))
            throw new ArgumentException("Use a literal repository-relative file path.", nameof(path));
    }

    public Task<IAdvisorWorkspace> OpenAdvisorAsync(CancellationToken ct = default) => OpenAdvisorAsync("HEAD", ct);

    public async Task<IAdvisorWorkspace> OpenAdvisorAsync(string reference, CancellationToken ct = default)
    {
        var revision = (await GitText(repository, ct, "rev-parse", "--verify", "--end-of-options", reference + "^{commit}")).Trim();
        return new AdvisorWorkspace(repository, revision);
    }

    private void Validate(WriterWorkspace workspace)
    {
        ValidateOwnership(workspace);
        if (!Directory.Exists(workspace.RootPath) || !File.Exists(Path.Combine(workspace.RootPath, ".git")))
            throw new InvalidOperationException("Workspace is incomplete; preserve remaining files and resolve it manually before retrying cleanup.");
        RejectLinks(workspace.RootPath);
        var marker = Path.Combine(workspace.RootPath, ".git");
        if ((File.GetAttributes(marker) & FileAttributes.ReparsePoint) != 0 || File.ReadAllText(marker) != workspace.GitMarker)
            throw new InvalidOperationException("Worktree registration has changed; preserve it for manual inspection.");
    }

    private void ValidateOwnership(WriterWorkspace workspace)
    {
        if (!writers.TryGetValue(workspace.AgentId, out var owned) || !ReferenceEquals(owned, workspace))
            throw new InvalidOperationException("Workspace is not owned by this manager or has already been removed.");
    }

    private static string NearestExisting(string path)
    {
        var directory = Path.GetDirectoryName(path)!;
        while (!Directory.Exists(directory)) directory = Path.GetDirectoryName(directory)!;
        return directory;
    }

    private static void RejectLinks(string path)
    {
        for (var directory = new DirectoryInfo(path); directory is not null; directory = directory.Parent)
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Managed worktree paths must not traverse symbolic links or junctions.");
    }

    private sealed class AdvisorWorkspace(string repo, string revision) : IAdvisorWorkspace
    {
        public async Task<IReadOnlyList<string>> ListFilesAsync(CancellationToken ct = default)
        {
            var files = await GitText(repo, ct, "ls-tree", "-r", "--name-only", "-z", revision);
            return files.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }

        public async Task<byte[]> ReadFileAsync(string repositoryRelativePath, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRelativePath);
            if (repositoryRelativePath.Contains('\\') || repositoryRelativePath.Contains('\0') || repositoryRelativePath.StartsWith('/') ||
                repositoryRelativePath.Split('/').Any(p => p is "" or "." or ".."))
                throw new ArgumentException("Use a literal repository-relative file path.", nameof(repositoryRelativePath));
            var entry = await GitText(repo, ct, "--literal-pathspecs", "ls-tree", "-z", revision, "--", repositoryRelativePath);
            var tab = entry.IndexOf('\t');
            if (tab < 0 || entry[(tab + 1)..] != repositoryRelativePath + "\0")
                throw new FileNotFoundException("File is not in the committed snapshot.", repositoryRelativePath);
            var metadata = entry[..tab].Split(' ');
            if (metadata[1] != "blob") throw new FileNotFoundException("Path is not a file in this repository.", repositoryRelativePath);
            // Read the object bytes, never follow symlinks or invoke checkout/smudge filters.
            return await Git(repo, ct, "cat-file", "blob", metadata[2]);
        }
    }

    private static async Task<string> GitText(string cwd, CancellationToken ct, params string[] args)
        => Encoding.UTF8.GetString(await Git(cwd, ct, args));

    // Also used by PlainFolderCopy: hooks, fsmonitor and clean/smudge filters off, a closed stdin and a time limit.
    internal static async Task<byte[]> Git(string cwd, CancellationToken ct, params string[] args)
    {
        string[] safe = ["-c", "core.longpaths=true", "-c", "core.hooksPath=" + (OperatingSystem.IsWindows() ? "NUL" : "/dev/null"), "-c", "core.fsmonitor=false"];
        var config = Encoding.UTF8.GetString(await Run("git", [.. safe, "config", "--null", "--list"], cwd, ct, git: true));
        var filters = config.Split('\0').Select(entry => entry.Split('\n')[0])
            .Where(key => key.StartsWith("filter.", StringComparison.OrdinalIgnoreCase))
            .Select(key => key[..key.LastIndexOf('.')]).Distinct(StringComparer.OrdinalIgnoreCase);
        var disabledFilters = filters.SelectMany(filter => new[] { "-c", filter + ".clean=", "-c", filter + ".smudge=", "-c", filter + ".process=", "-c", filter + ".required=false" }).ToArray();
        return await Run("git", [.. safe, .. disabledFilters, .. args], cwd, ct, git: true);
    }

    private static async Task<byte[]> Run(string executable, IReadOnlyList<string> args, string cwd, CancellationToken ct, bool git = false)
    {
        if (!git) return await RunSetupProcess(executable, args, cwd, ct);
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = cwd, UseShellExecute = false, CreateNoWindow = true,
            // QA-02: git gets an empty, closed stdin rather than the core's own (the pipe from the app), so nothing can wait on it.
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        if (git)
        {
            // Inherited Git routing variables must not redirect operations into another repository.
            foreach (var key in info.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
                info.Environment.Remove(key);
            info.Environment["GIT_TERMINAL_PROMPT"] = "0";
            info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        }
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start command.");
        process.StandardInput.Close();
        using var output = new MemoryStream();
        var stdout = process.StandardOutput.BaseStream.CopyToAsync(output);
        var stderr = process.StandardError.ReadToEndAsync();
        var command = "git " + string.Join(' ', args.SkipWhile((arg, i) => arg == "-c" || (i > 0 && args[i - 1] == "-c")).Take(2));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(GitTimeout);
        try { await process.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await process.WaitForExitAsync(CancellationToken.None);
            if (ct.IsCancellationRequested) throw;
            throw new TimeoutException($"{command} did not finish within {GitTimeout.TotalSeconds:0} seconds in {cwd}, so it was stopped.");
        }
        // A process git started can keep the output pipes open after git exits; never wait on it without a limit.
        try { await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(5), ct); }
        catch (TimeoutException) { throw new TimeoutException($"{command} finished, but a program it started kept its output open in {cwd}."); }
        if (process.ExitCode != 0) throw new InvalidOperationException($"Command failed with exit {process.ExitCode}: {await stderr}");
        return output.ToArray();
    }

    private static async Task<byte[]> RunSetupProcess(string executable, IReadOnlyList<string> args, string cwd, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = cwd, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var job = OperatingSystem.IsWindows() ? WindowsSetupJob.Start(info, ct) : null;
        using var process = job?.Process ?? Process.Start(info) ?? throw new InvalidOperationException("Could not start setup.");
        using var outputStream = job?.StandardOutput ?? process.StandardOutput.BaseStream;
        using var errorStream = job?.StandardError ?? process.StandardError.BaseStream;
        using var drainCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task<byte[]>? stderr = null;
        Task<byte[]>? stdout = null;
        try
        {
            stdout = Drain(outputStream, 0, drainCancellation.Token);
            stderr = Drain(errorStream, 64 * 1024, drainCancellation.Token);
            await process.WaitForExitAsync(ct);
            // A setup is a finite command, not a daemon launcher. Release children retaining inherited pipes.
            job?.Terminate();
            drainCancellation.CancelAfter(TimeSpan.FromSeconds(2));
            try { await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(3), ct); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            { throw new InvalidOperationException("Setup output remained open after the command exited."); }
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"Setup failed with exit {process.ExitCode}: {Encoding.UTF8.GetString(await stderr)}");
            return [];
        }
        finally
        {
            job?.Terminate();
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            drainCancellation.Cancel();
            outputStream.Dispose();
            errorStream.Dispose();
            // Observe drain failures without allowing inherited handles to hold the manager gate indefinitely.
            var drains = Task.WhenAll(stdout ?? Task.FromResult(Array.Empty<byte>()), stderr ?? Task.FromResult(Array.Empty<byte>()));
            try { await drains.WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (Exception)
            {
                _ = drains.ContinueWith(t => _ = t.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
    }

    private static async Task<byte[]> Drain(Stream stream, int retainedBytes, CancellationToken ct)
    {
        using var captured = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(buffer, ct)) != 0)
        {
            var keep = Math.Min(count, retainedBytes - (int)captured.Length);
            if (keep > 0) captured.Write(buffer, 0, keep);
        }
        return captured.ToArray();
    }
}
