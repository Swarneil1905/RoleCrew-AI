using System.Security.Cryptography;
using System.Text;
using RoleCrew.Runtimes;

namespace RoleCrew.Engine;

// One instance per turn. Persist correlation and digests; arguments and opaque results stay in the runtime.
internal sealed class TurnTools(string turnId)
{
    private readonly Dictionary<string, string> open = new();
    internal (string Type, object Payload)? Record(RuntimeEvent item)
    {
        switch (item)
        {
            case ToolCallStarted start:
                open.Add(start.ToolCallId, start.Name);
                return ("tool.started", new { turnId, toolCallId = start.ToolCallId, name = start.Name,
                    argsDigest = Digest(start.Args.GetRawText()) });
            case ToolCallCompleted end:
                if (!open.Remove(end.ToolCallId, out var name)) throw new InvalidOperationException("Unexpected tool completion.");
                return ("tool.completed", new { turnId, toolCallId = end.ToolCallId, name, ok = end.Ok,
                    resultDigest = Digest(end.Result?.GetRawText() ?? "null"),
                    text = end.TerminalText is { Length: > 32768 } ? "[Output exceeds 32,768 characters.]" : end.TerminalText });
            default: return null;
        }
    }
    private static string Digest(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
