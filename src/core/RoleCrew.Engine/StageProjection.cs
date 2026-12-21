using System.Text.Json;

namespace RoleCrew.Engine;

// Per subscription. Links use the committed sender and recipient, never a model's claim about who acted.
public sealed class StageProjection
{
    private readonly Dictionary<string, string> turns = new();
    private readonly Dictionary<string, (string From, string To)> handoffs = new();
    public sealed record Link(string fromAgent, string toAgent, string label, string state);

    public Link? Append(string type, JsonElement p)
    {
        string? Field(string name) => p.TryGetProperty(name, out var value) ? value.GetString() : null;
        switch (type)
        {
            case "turn.started" when Field("agentId") is { } agent:
                var turn = Field("turnId")!;
                // The enclosing handoff already carries both directions of a delegated worker's turn.
                if (turn.StartsWith("worker-", StringComparison.Ordinal) && handoffs.ContainsKey(turn[7..])) return null;
                turns[turn] = agent;
                return new("you", agent, "Working", "working");
            case "turn.completed" when turns.Remove(Field("turnId")!, out var who) && Field("stopReason") == "completed":
                return new(who, "you", "Done", "done");
            case "rolecrew.handoff.started":
                var from = Field("fromAgent")!;
                var to = Field("toAgent")!;
                handoffs[Field("handoffId")!] = (from, to);
                return new(from, to, "Handed off", "working");
            case "rolecrew.handoff.completed" when handoffs.Remove(Field("handoffId")!, out var pair) && Field("status") == "completed":
                return new(pair.To, pair.From, "Returned", "done");
            case "rolecrew.approval.requested" when Field("agentId") is { } requester:
                var label = Field("kind") switch { "write" => "Edit", "ask_human" => "Question", "command" => "Command", _ => "Approval" };
                return new(requester, "you", label, "waiting");
        }
        return null;
    }
}
