using System.Diagnostics;
using System.Text;

namespace RoleCrew.Workspaces;

public sealed class WriterWorkspace
{
    internal WriterWorkspace(string agentId, string rootPath, string revision, string gitMarker)
        => (AgentId, RootPath, Revision, GitMarker) = (agentId, rootPath, revision, gitMarker);
    public string AgentId { get; }
    public string RootPath { get; }
    internal string Revision { get; }
    internal string GitMarker { get; }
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

    public async Task<WriterWorkspace> CreateWriterAsync(string agentId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
        await gate.WaitAsync(ct);
        try
        {
            if (writers.ContainsKey(agentId)) throw new InvalidOperationException("Writer already owns a worktree.");
            var revision = (await GitText(repository, ct, "rev-parse", "--verify", "HEAD^{commit}")).Trim();
            Directory.CreateDirectory(root);
            RejectLinks(root);
            var path = Path.Combine(root, Guid.NewGuid().ToString("N"));
            // Never force creation/removal or delete files after a failed Git operation.
            await GitText(repository, ct, "worktree", "add", "--detach", "--", path, revision);
            var workspace = new WriterWorkspace(agentId, path, revision, await File.ReadAllTextAsync(Path.Combine(path, ".git"), ct));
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
            Validate(workspace);
            var tracked = await GitText(workspace.RootPath, ct, "ls-files", "-v", "-z");
            if (tracked.Split('\0', StringSplitOptions.RemoveEmptyEntries).Any(entry => !entry.StartsWith("H ", StringComparison.Ordinal)))
                throw new InvalidOperationException("Worktree has hidden index entries; clear assume-unchanged or sparse-checkout settings before cleanup.");
            var status = await GitText(workspace.RootPath, ct, "status", "--porcelain=v1", "--untracked-files=all", "--ignored=matching");
            if (status.Length != 0) throw new InvalidOperationException("Worktree contains edits or local files; preserve or remove them before cleanup.");
            var tip = (await GitText(workspace.RootPath, ct, "rev-parse", "HEAD")).Trim();
            if (tip != workspace.Revision) throw new InvalidOperationException("Worktree has moved to another commit; preserve it before cleanup.");
            await GitText(repository, ct, "worktree", "remove", "--", workspace.RootPath);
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

    public async Task<IAdvisorWorkspace> OpenAdvisorAsync(CancellationToken ct = default)
    {
        var revision = (await GitText(repository, ct, "rev-parse", "--verify", "HEAD^{commit}")).Trim();
        return new AdvisorWorkspace(repository, revision);
    }

    private void Validate(WriterWorkspace workspace)
    {
        if (!writers.TryGetValue(workspace.AgentId, out var owned) || !ReferenceEquals(owned, workspace))
            throw new InvalidOperationException("Workspace is not owned by this manager or has already been removed.");
        RejectLinks(workspace.RootPath);
        var marker = Path.Combine(workspace.RootPath, ".git");
        if ((File.GetAttributes(marker) & FileAttributes.ReparsePoint) != 0 || File.ReadAllText(marker) != workspace.GitMarker)
            throw new InvalidOperationException("Worktree registration has changed; preserve it for manual inspection.");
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

    private static async Task<byte[]> Git(string cwd, CancellationToken ct, params string[] args)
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
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = cwd, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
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
        using var output = new MemoryStream();
        var stdout = process.StandardOutput.BaseStream.CopyToAsync(output);
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(ct); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(stdout, stderr);
            throw;
        }
        await Task.WhenAll(stdout, stderr);
        if (process.ExitCode != 0) throw new InvalidOperationException($"Command failed with exit {process.ExitCode}: {await stderr}");
        return output.ToArray();
    }
}
