using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Schema;

namespace RoleCrew.EventStore;

internal sealed class EventContract(IEnumerable<string>? knownSecrets, Func<string, string>? redact)
{
    private readonly string[] secrets = (knownSecrets ?? []).Where(s => !string.IsNullOrEmpty(s))
        .Distinct().OrderByDescending(s => s.Length).ToArray();
    private static readonly Regex Credential = new(
        @"(?:sk-(?:ant-|proj-)?[A-Za-z0-9_-]{16,}|gh[pousr]_[A-Za-z0-9_]{20,}|github_pat_[A-Za-z0-9_]{20,}|AIza[A-Za-z0-9_-]{35}|Bearer\s+[A-Za-z0-9._~+/-]{16,})",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    private static readonly JsonSchema WireEvent = Build();
    private static readonly EvaluationOptions Validation = new() { RequireFormatValidation = true };

    internal static string Resource(string name)
    {
        using var stream = typeof(EventContract).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("Missing store resource " + name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static JsonSchema Build()
    {
        var options = new BuildOptions { SchemaRegistry = new SchemaRegistry() };
        var contract = JsonSchema.FromText(Resource("wire.json"), options);
        options.SchemaRegistry.Register(contract);
        return JsonSchema.FromText(JsonSerializer.Serialize(new Dictionary<string,string> {
            ["$ref"] = contract.BaseUri + "#/$defs/WireEvent" }), options);
    }

    internal string Scrub(string text)
    {
        foreach (var secret in secrets) text = text.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
        return Credential.Replace(redact?.Invoke(text) ?? text, "[REDACTED]");
    }

    internal void CheckId(string? id)
    {
        if (id != null && id != Scrub(id))
            throw new InvalidOperationException("A credential appeared in event metadata.");
    }

    internal void CheckStreamBoundary(string previous, string delta)
    {
        // Individually clean chunks can reconstruct a credential in the materialized conversation.
        var joined = previous + delta;
        if (Scrub(joined) != joined)
            throw new InvalidOperationException("Message chunks would expose a credential.");
    }

    private JsonNode? Clean(JsonElement element, string? field = null)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var obj = new JsonObject();
                foreach (var prop in element.EnumerateObject()) {
                    CheckId(prop.Name);
                    obj.Add(prop.Name, Clean(prop.Value, prop.Name));
                }
                return obj;
            case JsonValueKind.Array:
                return new JsonArray(element.EnumerateArray().Select(child => Clean(child, field)).ToArray());
            case JsonValueKind.String:
                var value = element.GetString()!;
                if (field == "patch") return JsonValue.Create(Scrub(value));
                if (field is "text" or "detail" or "goal" or "value" or "message" or "note" or "reason"
                    or "instructions" or "recovery" or "task" or "consent" or "stopReason" or "summary")
                    return JsonValue.Create(Scrub(value));
                CheckId(value);
                return JsonValue.Create(value);
            default: return JsonNode.Parse(element.GetRawText());
        }
    }

    internal EventData Prepare(string runId, long seq, EventData item)
    {
        CheckId(runId); CheckId(item.EventId); CheckId(item.Actor.Id);
        CheckId(item.CausationId); CheckId(item.CorrelationId);
        var payload = JsonSerializer.SerializeToElement(Clean(item.Payload));
        var wire = JsonSerializer.SerializeToElement(new {
            runId, seq, eventId = item.EventId, type = item.Type, version = item.Version,
            actor = new { kind = item.Actor.Kind, id = item.Actor.Id }, at = item.At.UtcDateTime,
            correlationId = item.CorrelationId, causationId = item.CausationId, payload
        });
        if (!WireEvent.Evaluate(wire, Validation).IsValid)
            throw new InvalidOperationException("Event does not match the RoleCrew protocol.");
        return item with { Payload = payload, At = item.At.ToUniversalTime() };
    }
}
