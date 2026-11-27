using System.Text.Json;

namespace RoleCrew.Runtimes.Codex;

internal static class CodexPatch
{
    // Add/delete payloads contain file contents. Updates already contain a unified patch.
    internal static IEnumerable<FilePatch> Read(JsonElement changes, string itemId, string state)
    {
        foreach (var change in changes.EnumerateArray())
        {
            var path = change.GetProperty("path").GetString() ?? throw new JsonException("Missing change path.");
            var diff = change.GetProperty("diff").GetString() ?? throw new JsonException("Missing patch.");
            var kind = change.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.Object
                ? k.GetProperty("type").GetString() : "update";
            var lines = diff.Split('\n');
            var count = lines.Length - (lines[^1].Length == 0 ? 1 : 0);
            int added = 0, removed = 0;
            // Keep event frames and the review DOM bounded. Larger files still expose exact counts.
            string? patch = diff.Length <= 32768 && count <= 2000 ? diff : null;
            if (kind is "add" or "delete")
            {
                bool add = kind == "add";
                if (add) added = count; else removed = count;
                if (patch != null && count != 0)
                {
                    var header = add ? $"@@ -0,0 +1,{count} @@" : $"@@ -1,{count} +0,0 @@";
                    patch = header + "\n" + string.Join("\n", lines.Take(count).Select(line => (add ? "+" : "-") + line));
                    if (!diff.EndsWith('\n')) patch += "\n\\ No newline at end of file";
                }
            }
            else
            {
                bool inHunk = false;
                foreach (var line in lines)
                {
                    if (line.StartsWith("@@", StringComparison.Ordinal)) inHunk = true;
                    else if (line.StartsWith('+') && (inHunk || !line.StartsWith("+++ ", StringComparison.Ordinal))) added++;
                    else if (line.StartsWith('-') && (inHunk || !line.StartsWith("--- ", StringComparison.Ordinal))) removed++;
                }
            }
            FilePatch entry = state == "applied" ? new FileChanged(path, added, removed) : new FilePatch(path, added, removed, state);
            yield return entry with { ProposalId = itemId, Patch = patch };
        }
    }
}
