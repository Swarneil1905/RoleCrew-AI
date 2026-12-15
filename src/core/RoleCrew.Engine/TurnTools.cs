using System.Security.Cryptography;
using System.Text;
using RoleCrew.Runtimes;

namespace RoleCrew.Engine;

// One instance per turn. Persist correlation and digests; arguments and opaque results stay in the runtime,
// except a short summary of where the tool looked (QA-06), so the thread can say "read_file · src/app.js".
internal sealed class TurnTools(string turnId)
{
    private readonly Dictionary<string, string> open = new();
    internal (string Type, object Payload)? Record(RuntimeEvent item)
    {
        switch (item)
        {
            case ToolCallStarted start:
                open.Add(start.ToolCallId, start.Name);
                var digest = Digest(start.Args.GetRawText());
                return Summary(start.Name, start.Args) is { } summary
                    ? ("tool.started", (object)new { turnId, toolCallId = start.ToolCallId, name = start.Name, argsDigest = digest, summary })
                    : ("tool.started", (object)new { turnId, toolCallId = start.ToolCallId, name = start.Name, argsDigest = digest });
            case ToolCallCompleted end:
                if (!open.Remove(end.ToolCallId, out var name)) throw new InvalidOperationException("Unexpected tool completion.");
                return ("tool.completed", new { turnId, toolCallId = end.ToolCallId, name, ok = end.Ok,
                    resultDigest = Digest(end.Result?.GetRawText() ?? "null"),
                    text = end.TerminalText is { Length: > 32768 } ? "[Output exceeds 32,768 characters.]" : end.TerminalText });
            default: return null;
        }
    }
    // Only fields that name a place or a search, never content: a propose_write call shows its path, not the file it writes.
    private static readonly string[] SummaryFields = ["path", "query"];
    internal static string? Summary(string tool, System.Text.Json.JsonElement args)
    {
        if (!(WorkspaceTools.Handles(tool) || tool == WorkspaceTools.ProposeWrite.Name) || args.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
        foreach (var field in SummaryFields)
            if (args.TryGetProperty(field, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String && value.GetString() is { Length: > 0 } text)
                return text.Length > 120 ? text[..117] + "..." : text;
        return null;
    }

    private static string Digest(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
