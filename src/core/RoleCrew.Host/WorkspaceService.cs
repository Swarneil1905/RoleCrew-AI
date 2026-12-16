using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using RoleCrew.Protocol;

namespace RoleCrew.Host;

/// <summary>Folders the owner chose this session. The id is derived from the full path, so reopening a folder gives the same id.</summary>
public sealed class WorkspaceService
{
    private readonly Dictionary<string, string> opened = [];
    // Each git command gets this long. Four commands at most stay under the app's 30-second request limit.
    internal static TimeSpan GitLimit { get; set; } = TimeSpan.FromSeconds(6);

    public async Task<WorkspaceStatus> OpenAsync(string path, CancellationToken ct)
    {
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Choose a full folder path.");
        var full = Path.GetFullPath(path);
        if (!Directory.Exists(full)) throw new DirectoryNotFoundException("That folder does not exist.");
        var id = "ws-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full.ToLowerInvariant())))[..12].ToLowerInvariant();
        lock (opened) opened[id] = full;
        return await StatusAsync(id, ct);
    }

    public async Task<WorkspaceStatus> StatusAsync(string workspaceId, CancellationToken ct)
    {
        string path;
        lock (opened) path = opened.TryGetValue(workspaceId, out var known) ? known : throw new KeyNotFoundException("Open this folder first.");
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException("That folder no longer exists.");
        var inside = (await Git(path, ct, "rev-parse", "--is-inside-work-tree")) is { ExitCode: 0 } probe && probe.Output.Trim() == "true";
        if (!inside) return new() { WorkspaceId = workspaceId, Path = path, Branch = null, Files = [], IsRepository = false,
            NestedRepository = NestedRepository(path) };
        var branch = (await Git(path, ct, "rev-parse", "--abbrev-ref", "HEAD")) is { ExitCode: 0 } head ? head.Output.Trim() : null;
        // A repository with no commits has no HEAD: report no branch name rather than the literal "HEAD".
        if (branch == "HEAD") branch = (await Git(path, ct, "symbolic-ref", "--short", "HEAD")) is { ExitCode: 0 } sym ? sym.Output.Trim() : null;
        var counts = new Dictionary<string, (long Added, long Removed)>();
        if ((await Git(path, ct, "diff", "--numstat", "HEAD")) is { ExitCode: 0 } numstat)
            foreach (var line in numstat.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Split('\t', 3);
                if (parts.Length == 3) counts[parts[2].Trim()] = (long.TryParse(parts[0], out var a) ? a : 0, long.TryParse(parts[1], out var r) ? r : 0);
            }
        var files = new List<FileChange>();
        var status = await Git(path, ct, "status", "--porcelain=v1", "-z", "--untracked-files=all");
        if (status.ExitCode == 0)
            foreach (var entry in status.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(e => e.Length > 3))
            {
                var file = entry[3..];
                var (added, removed) = counts.GetValueOrDefault(file);
                files.Add(new() { Path = file, Added = added, Removed = removed });
            }
        return new() { WorkspaceId = workspaceId, Path = path, Branch = branch, Files = files, IsRepository = true };
    }

    /// <summary>QA-09: a folder that wraps a repository (a download unzipped one level deep) gets that repository offered.
    /// Only the first level is checked, in name order, so a large folder costs one directory listing.</summary>
    internal static string? NestedRepository(string folder)
    {
        try
        {
            return Directory.EnumerateDirectories(folder).Order(StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(child => Path.Exists(Path.Combine(child, ".git")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static async Task<(int ExitCode, string Output)> Git(string folder, CancellationToken ct, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        try
        {
            using var process = Process.Start(start)!;
            process.StandardInput.Close();
            // QA-14: read both pipes. Git can print many line-ending warnings to stderr; an unread pipe fills and git waits forever.
            var output = process.StandardOutput.ReadToEndAsync(ct);
            var errors = process.StandardError.ReadToEndAsync(ct);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(GitLimit);
            try { await process.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // A slow command is treated as failed, so New run still gets an answer well within its 30-second request limit.
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return (-1, "");
            }
            try { await Task.WhenAll(output, errors).WaitAsync(TimeSpan.FromSeconds(5), ct); }
            catch (TimeoutException) { return (-1, ""); }
            return (process.ExitCode, await output);
        }
        catch (System.ComponentModel.Win32Exception) { return (-1, ""); }
    }
}
