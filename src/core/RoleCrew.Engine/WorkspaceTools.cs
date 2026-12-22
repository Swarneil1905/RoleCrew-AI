using System.Text;
using System.Text.Json;
using RoleCrew.Runtimes;
using RoleCrew.Workspaces;

namespace RoleCrew.Engine;

// Read-only tools over the committed snapshot of a run's workspace. Paths stay repository-relative.
public sealed class WorkspaceTools
{
    private const int MaxListed = 500, MaxRead = 64 * 1024, MaxHits = 50, MaxScanned = 200, MaxScanBytes = 256 * 1024;
    private readonly string repository;
    private readonly string revision;
    private Task<IAdvisorWorkspace>? opened;

    private WorkspaceTools(string repository, string revision) => (this.repository, this.revision) = (repository, revision);

    // Reserved workspace ID for runs without a folder. Never resolve it relative to the host's directory.
    public const string TextOnly = "rolecrew:text-only";
    public static WorkspaceTools? For(string workspace, string revision = "HEAD") =>
        workspace != TextOnly && (File.Exists(Path.Combine(workspace, ".git")) || Directory.Exists(Path.Combine(workspace, ".git"))) ? new(workspace, revision) : null;

    private static ToolDefinition Tool(string name, string description, object properties, params string[] required) =>
        new(name, description, JsonSerializer.SerializeToElement(new { type = "object", properties, required, additionalProperties = false }));

    public static IReadOnlyList<ToolDefinition> Definitions { get; } = [
        Tool("list_files", "List the files in the workspace, relative to its root.", new { }),
        Tool("read_file", "Read one text file. Give its path relative to the workspace root, with forward slashes.",
            new { path = new { type = "string" } }, "path"),
        Tool("search", "Find lines that contain a literal text in the workspace files, ignoring case.",
            new { query = new { type = "string" } }, "query")];

    public static ToolDefinition ProposeWrite { get; } = Tool("propose_write",
        "Propose the complete new content of one file. The owner reviews the diff first; an approved change is committed on your own branch.",
        new { path = new { type = "string" }, content = new { type = "string" } }, "path", "content");

    public static bool Handles(string name) => Definitions.Any(tool => tool.Name == name);

    public async Task<string> InvokeAsync(string name, JsonElement args, CancellationToken ct)
    {
        // Advisor snapshots never write, so the managed root is never used.
        var space = await (opened ??= new WorkspaceManager(repository, Path.GetTempPath()).OpenAdvisorAsync(revision, ct));
        string Text(string key) => args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : throw new FormatException($"Give a {key}.");
        switch (name)
        {
            case "list_files":
                var files = (await space.ListFilesAsync(ct)).Order(StringComparer.Ordinal).ToArray();
                return string.Join('\n', files.Take(MaxListed)) + (files.Length > MaxListed ? $"\n{files.Length - MaxListed} more. Use search, or read_file with a known path." : "");
            case "read_file":
                var bytes = await Read(space, Text("path"), ct);
                if (Array.IndexOf(bytes, (byte)0) >= 0) throw new FormatException("This file is not text.");
                return Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, MaxRead)) + (bytes.Length > MaxRead ? "\n[Truncated at 64 KB.]" : "");
            case "search":
                var query = Text("query");
                var hits = new List<string>();
                foreach (var path in (await space.ListFilesAsync(ct)).Order(StringComparer.Ordinal).Take(MaxScanned))
                {
                    var data = await Read(space, path, ct);
                    if (data.Length > MaxScanBytes || Array.IndexOf(data, (byte)0) >= 0) continue;
                    var lines = Encoding.UTF8.GetString(data).Split('\n');
                    for (var i = 0; i < lines.Length && hits.Count < MaxHits; ++i)
                        if (lines[i].Contains(query, StringComparison.OrdinalIgnoreCase))
                            hits.Add($"{path}:{i + 1}: {lines[i].Trim()[..Math.Min(lines[i].Trim().Length, 200)]}");
                    if (hits.Count >= MaxHits) break;
                }
                return hits.Count == 0 ? "No matches." : string.Join('\n', hits);
            default: throw new FormatException("Unknown workspace tool.");
        }
    }

    private static async Task<byte[]> Read(IAdvisorWorkspace space, string path, CancellationToken ct)
    {
        try { return await space.ReadFileAsync(path, ct); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { throw new FormatException("Use a literal path relative to the workspace root, with forward slashes."); }
        catch (FileNotFoundException) { throw new FormatException("No such file in the workspace snapshot."); }
    }
}
