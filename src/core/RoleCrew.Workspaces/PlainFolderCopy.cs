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
    public static async Task<ApplyResult> ApplyAsync(string folder, string copy, string branchPrefix, string backupFolder, CancellationToken ct = default)
    {
        folder = Path.GetFullPath(folder);
        var copied = new List<string>();
        var skipped = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var refs = Encoding.UTF8.GetString(await WorkspaceManager.Git(copy, ct, "for-each-ref", "--format=%(refname:short)", "refs/heads/" + branchPrefix));
        foreach (var branch in refs.Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal))
        {
            var names = Encoding.UTF8.GetString(await WorkspaceManager.Git(copy, ct, "diff", "--name-only", "--no-renames", "-z", BaseTag, branch));
            foreach (var path in names.Split('\0', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal))
            {
                if (!seen.Add(path)) { skipped.Add(path); continue; }
                var content = await Blob(copy, branch, path, ct);
                var original = await Blob(copy, BaseTag, path, ct);
                var target = Path.GetFullPath(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar)));
                var inside = target.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                var current = inside && File.Exists(target) ? await File.ReadAllBytesAsync(target, ct) : null;
                // Writers cannot delete files. Anything else unexpected is skipped: the owner's own edit wins over the run's.
                if (content == null || !inside || !SameBytes(current, original) ||
                    (current != null && (File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0))
                { skipped.Add(path); continue; }
                if (current != null)
                {
                    var backup = Path.Combine(backupFolder, path.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    await File.WriteAllBytesAsync(backup, current, ct);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await File.WriteAllBytesAsync(target, content, ct);
                copied.Add(path);
            }
        }
        return new(copied, skipped, backupFolder);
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
