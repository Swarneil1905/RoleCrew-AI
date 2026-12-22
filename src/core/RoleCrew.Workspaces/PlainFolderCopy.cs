using System.Text;

namespace RoleCrew.Workspaces;

/// <summary>
/// QA-10: a folder that is not a git repository (a resume folder in OneDrive, say) runs on a private git copy under the
/// profile. Agents read the copy and writers commit to their branches in it, exactly as in a repository. The real folder
/// changes only when the owner accepts: each changed file is copied back and the file it replaces is backed up first.
/// </summary>
public static class PlainFolderCopy
{
    public const int MaxFiles = 2000;
    public const long MaxBytes = 100L * 1024 * 1024;
    private const string BaseTag = "rolecrew-base";

    public sealed record ApplyResult(IReadOnlyList<string> Copied, IReadOnlyList<string> Skipped, string BackupFolder);

    /// <summary>Copies the folder's regular files into <paramref name="copyRoot"/>/repo and commits them as the base. Returns the repository path.</summary>
    public static async Task<string> CreateAsync(string folder, string copyRoot, CancellationToken ct = default)
    {
        folder = Path.GetFullPath(folder);
        // Links and junctions are skipped, so a copy never reaches outside the folder; so is any .git inside it.
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var files = new List<string>();
        long bytes = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*", options))
        {
            var relative = Path.GetRelativePath(folder, file);
            if (relative.Split(Path.DirectorySeparatorChar).Contains(".git", StringComparer.OrdinalIgnoreCase)) continue;
            files.Add(relative);
            bytes += new FileInfo(file).Length;
            if (files.Count > MaxFiles || bytes > MaxBytes)
                throw new ArgumentException($"This folder is too large for a private copy (over {MaxFiles:N0} files or {MaxBytes / 1024 / 1024} MB). " +
                    "Choose a smaller folder, or make it a git repository.");
        }
        var repo = Path.Combine(Path.GetFullPath(copyRoot), "repo");
        Directory.CreateDirectory(repo);
        try
        {
            foreach (var relative in files)
            {
                ct.ThrowIfCancellationRequested();
                var target = Path.Combine(repo, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(Path.Combine(folder, relative), target);
            }
            await WorkspaceManager.Git(repo, ct, "init", "-q", "-b", "main");
            // Exact bytes in and out: no line-ending or text conversion, whatever the owner's global git settings say.
            await WorkspaceManager.Git(repo, ct, "config", "core.autocrlf", "false");
            await File.WriteAllTextAsync(Path.Combine(repo, ".git", "info", "attributes"), "* -text\n", ct);
            await WorkspaceManager.Git(repo, ct, "add", "-A");
            await WorkspaceManager.Git(repo, ct, "-c", "user.name=RoleCrew", "-c", "user.email=rolecrew@localhost", "-c", "commit.gpgsign=false",
                "commit", "-q", "--allow-empty", "-m", "Copy of " + Path.GetFileName(folder));
            await WorkspaceManager.Git(repo, ct, "tag", BaseTag);
            return repo;
        }
        catch
        {
            TryDelete(Path.GetFullPath(copyRoot));
            throw;
        }
    }

    /// <summary>
    /// Copies every file the run's writer branches (those starting with <paramref name="branchPrefix"/>) changed back into the
    /// folder. A file that changed in the folder since the copy was made, or that two writers both changed, is skipped, never overwritten.
    /// </summary>
    public static async Task<ApplyResult> ApplyAsync(string folder, string copy, string branchPrefix, string backupFolder, CancellationToken ct = default,
        IReadOnlySet<(string Branch, string Path)>? approved = null)
    {
        folder = Path.GetFullPath(folder);
        var copied = new List<string>();
        var skipped = new List<string>();
        var paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var candidates = new List<(string Branch, string Path)>();
        var refs = Encoding.UTF8.GetString(await WorkspaceManager.Git(copy, ct, "for-each-ref", "--format=%(refname:short)", "refs/heads/" + branchPrefix));
        foreach (var branch in refs.Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal))
        {
            var allowed = approved?.Where(change => change.Branch == branch).Select(change => change.Path).ToHashSet(paths);
            if (allowed?.Count == 0) continue;
            var names = Encoding.UTF8.GetString(await WorkspaceManager.Git(copy, ct, "diff", "--name-only", "--no-renames", "-z", BaseTag, branch));
            foreach (var path in names.Split('\0', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal))
                if (allowed == null || allowed.Contains(path)) candidates.Add((branch, path));
        }
        // Discover collisions before touching any destination. Neither writer wins by sorting first.
        foreach (var group in candidates.GroupBy(change => change.Path, paths))
        {
            var path = group.Key;
            if (group.Count() != 1) { skipped.Add(path); continue; }
            var target = Path.Combine(folder, path);
            var backup = Path.Combine(backupFolder, path);
            var content = await Blob(copy, group.Single().Branch, path, ct);
            var original = await Blob(copy, BaseTag, path, ct);
            if (content == null || !SafePath(folder, path) || (original != null && !SafePath(backupFolder, path)))
            { skipped.Add(path); continue; }
            var current = File.Exists(target) ? await File.ReadAllBytesAsync(target, ct) : null;
            if (!SameBytes(current, original)) { skipped.Add(path); continue; }
            if (current != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                await File.WriteAllBytesAsync(backup, current, ct);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllBytesAsync(target, content, ct);
            copied.Add(path);
        }
        return new(copied, skipped, backupFolder);
    }

    // A directory can have been replaced by a junction since the private copy was made.
    // Check from the root down before reading even the original bytes through that path.
    private static bool SafePath(string root, string path)
    {
        if (Path.IsPathRooted(path) || path.Contains('\\') || path.Contains(':')) return false;
        var parts = path.Split('/');
        if (parts.Any(part => part is "" or "." or ".." || part.Equals(".git", StringComparison.OrdinalIgnoreCase))) return false;
        var current = root;
        for (var i = 0; i <= parts.Length; i++)
        {
            try
            {
                var attributes = File.GetAttributes(current);
                if ((attributes & FileAttributes.ReparsePoint) != 0 ||
                    attributes.HasFlag(FileAttributes.Directory) != (i < parts.Length)) return false;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
            if (i < parts.Length) current = Path.Combine(current, parts[i]);
        }
        return true;
    }

    private static bool SameBytes(byte[]? a, byte[]? b) => a == null || b == null ? a == b : a.AsSpan().SequenceEqual(b);

    private static async Task<byte[]?> Blob(string repo, string revision, string path, CancellationToken ct)
    {
        try { return await WorkspaceManager.Git(repo, ct, "cat-file", "blob", revision + ":" + path); }
        catch (InvalidOperationException) { return null; }
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(folder, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
