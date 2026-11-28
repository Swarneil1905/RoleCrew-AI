using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RoleCrew.CrewMcp;

// The one live turn a token speaks for. Tools can only ever act inside this run, as this agent.
public sealed record CrewScope(string RunId, string AgentId, string TurnId, string LeaseId);

// Forwards to the run's existing delegation path; the crew MCP server never runs a worker itself.
public delegate Task<string> CrewDelegation(CrewScope scope, string agentId, string task, CancellationToken ct);

public interface ICrewToolHost
{
    void PostMessage(CrewScope scope, string[]? to, string text);
    void UpdateLedger(CrewScope scope, string section, string op, string value);
    // kind is "review" or "question"; resolves when the owner answers.
    Task<string> AskOwnerAsync(CrewScope scope, string kind, string text, string[] files, CancellationToken ct);
    Task<string> DelegateAsync(CrewScope scope, string agentId, string task, CancellationToken ct);
}

public sealed class CrewToolDenied(string message) : Exception(message);

public sealed class CrewMcpServer(ICrewToolHost host)
{
    private readonly ConcurrentDictionary<string, CrewScope> tokens = new();
    private static readonly string[] Sections = ["goal", "facts", "plan", "decisions", "progress"];
    private static readonly string[] Operations = ["set", "append", "remove"];

    public string Issue(CrewScope scope)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        // One live turn per run: a relaunch replaces the previous turn's authority.
        foreach (var old in tokens.Where(x => x.Value.RunId == scope.RunId).Select(x => x.Key)) tokens.TryRemove(old, out _);
        tokens[token] = scope;
        return token;
    }

    public void Revoke(string token) => tokens.TryRemove(token, out _);

    public bool IsValid(string token) => tokens.ContainsKey(token);

    // Returns the JSON-RPC response line, or null for a notification.
    public async Task<string?> HandleAsync(string token, string line, CancellationToken ct)
    {
        JsonNode? id = null;
        try
        {
            var request = JsonNode.Parse(line) as JsonObject ?? throw new FormatException("Expected a JSON-RPC object.");
            id = request["id"]?.DeepClone();
            var method = request["method"]?.GetValue<string>() ?? throw new FormatException("Missing method.");
            if (id == null) return null; // notifications/initialized and friends
            var result = method switch
            {
                "initialize" => new JsonObject {
                    ["protocolVersion"] = request["params"]?["protocolVersion"]?.GetValue<string>() ?? "2025-06-18",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "rolecrew-crew", ["version"] = "1" } },
                "ping" => new JsonObject(),
                "tools/list" => new JsonObject { ["tools"] = Tools() },
                "tools/call" => await CallAsync(token, request["params"] as JsonObject, ct),
                _ => throw new FormatException("Unknown method " + method + ".")
            };
            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }.ToJsonString();
        }
        catch (Exception error) when (error is CrewToolDenied or FormatException or JsonException or InvalidOperationException)
        {
            var code = error is CrewToolDenied ? -32001 : error is InvalidOperationException ? -32000 : -32600;
            return Failure(id, code, error.Message);
        }
        catch (OperationCanceledException) { throw; }
        // Anything else may carry paths or secrets, so the caller only learns that it failed.
        catch (Exception) { return Failure(id, -32603, "The crew tool failed."); }
    }

    private static string Failure(JsonNode? id, int code, string message) => new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message } }.ToJsonString();

    private async Task<JsonObject> CallAsync(string token, JsonObject? call, CancellationToken ct)
    {
        var name = call?["name"]?.GetValue<string>() ?? throw new FormatException("Missing tool name.");
        var args = call["arguments"] as JsonObject ?? new JsonObject();
        if (!tokens.TryGetValue(token, out var scope)) throw new CrewToolDenied("This crew tool session is not active.");
        // A caller that names another run is refusing the binding, not choosing it.
        if (args["runId"] is { } named && named.GetValue<string>() != scope.RunId)
            throw new CrewToolDenied("This tool session belongs to a different run.");
        try
        {
            var text = name switch
            {
                "post_message" => PostMessage(scope, args),
                "update_ledger" => UpdateLedger(scope, args),
                "request_review" => await host.AskOwnerAsync(scope, "review", Text(args, "summary"), Files(args), ct),
                "ask_human" => await host.AskOwnerAsync(scope, "question", Text(args, "question"), [], ct),
                "delegate" => await host.DelegateAsync(scope, Text(args, "agentId", 200), Text(args, "task"), ct),
                _ => throw new FormatException("Unknown tool " + name + ".")
            };
            return Reply(text, false);
        }
        catch (Exception error) when (error is FormatException or InvalidOperationException or InvalidCastException)
        {
            return Reply(error.Message, true);
        }
    }

    private static JsonObject Reply(string text, bool failed) => new() {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }), ["isError"] = failed };

    private static string Text(JsonObject args, string field, int max = 100000)
    {
        var value = args[field] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        if (string.IsNullOrWhiteSpace(value) || value.Length > max) throw new FormatException($"'{field}' must be 1 to {max} characters.");
        return value;
    }

    private static string[] Files(JsonObject args) => args["files"] is JsonArray list
        ? list.Select(x => x?.GetValue<string>() ?? throw new FormatException("'files' must be strings.")).Take(100).ToArray() : [];

    private string PostMessage(CrewScope scope, JsonObject args)
    {
        string[]? to = args["to"] switch
        {
            null => null,
            JsonValue v when v.TryGetValue<string>(out var s) && s == "all" => null,
            JsonArray list when list.Count > 0 => list.Select(x => x?.GetValue<string>()).Distinct().Select(x =>
                string.IsNullOrWhiteSpace(x) ? throw new FormatException("'to' needs agent ids.") : x).ToArray(),
            _ => throw new FormatException("'to' must be \"all\" or a list of agent ids.")
        };
        host.PostMessage(scope, to, Text(args, "text"));
        return "Posted.";
    }

    private string UpdateLedger(CrewScope scope, JsonObject args)
    {
        var section = Text(args, "section", 20);
        var op = Text(args, "op", 20);
        if (!Sections.Contains(section) || !Operations.Contains(op)) throw new FormatException("Unknown ledger section or operation.");
        host.UpdateLedger(scope, section, op, Text(args, "value", 10000));
        return "Ledger updated.";
    }

    private static JsonArray Tools()
    {
        static JsonObject Tool(string name, string description, JsonObject properties, params string[] required) => new() {
            ["name"] = name, ["description"] = description,
            ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = properties,
                ["required"] = new JsonArray(required.Select(x => (JsonNode)x).ToArray()) } };
        static JsonObject Str(string d) => new() { ["type"] = "string", ["description"] = d };
        return new JsonArray(
            Tool("post_message", "Post a message into the crew thread.", new() {
                ["to"] = new JsonObject { ["description"] = "\"all\" or a list of agent ids." }, ["text"] = Str("Message text.") }, "text"),
            Tool("delegate", "Hand a task to a crew member through the run's delegation path.", new() {
                ["agentId"] = Str("Agent to delegate to."), ["task"] = Str("What they should do.") }, "agentId", "task"),
            Tool("request_review", "Ask the owner to review your work and wait for the answer.", new() {
                ["summary"] = Str("What to review."), ["files"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } } }, "summary"),
            Tool("update_ledger", "Update the run ledger.", new() {
                ["section"] = Str("goal, facts, plan, decisions or progress."), ["op"] = Str("set, append or remove."), ["value"] = Str("Entry text.") },
                "section", "op", "value"),
            Tool("ask_human", "Ask the owner a question and wait for the answer.", new() { ["question"] = Str("The question.") }, "question"));
    }
}
