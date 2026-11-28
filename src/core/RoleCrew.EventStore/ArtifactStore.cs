using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Json.Schema;

namespace RoleCrew.EventStore;

// Typed handoff artifacts (plan, report, diff, review): validated against the protocol schema and stored by content hash.
public sealed partial class ArtifactStore(string folder, SqliteEventStore events)
{
    private static readonly string[] Kinds = ["plan", "report", "diff", "review"];
    private static readonly JsonSchema Contract = JsonSchema.FromText(EventContract.Resource("wire.json"),
        new BuildOptions { SchemaRegistry = new SchemaRegistry() });
    private static readonly Dictionary<string, JsonSchema> Schemas = Kinds.ToDictionary(k => k, k => JsonSchema.FromText(
        JsonSerializer.Serialize(new Dictionary<string, string> { ["$ref"] = Contract.BaseUri + "#/$defs/" + char.ToUpperInvariant(k[0]) + k[1..] + "Artifact" }),
        new BuildOptions { SchemaRegistry = Registry() }));

    private static SchemaRegistry Registry()
    {
        var registry = new SchemaRegistry();
        registry.Register(Contract);
        return registry;
    }

    [GeneratedRegex("^[0-9a-f]{64}$")] private static partial Regex HashPattern();

    public static bool IsKind(string? kind) => kind != null && Schemas.ContainsKey(kind);

    public static void Validate(JsonElement artifact)
    {
        if (artifact.ValueKind != JsonValueKind.Object || !artifact.TryGetProperty("kind", out var kind) ||
            kind.ValueKind != JsonValueKind.String || !Schemas.TryGetValue(kind.GetString()!, out var schema) ||
            !schema.Evaluate(artifact).IsValid ||
            artifact.GetProperty("trace").GetProperty("fromSeq").GetInt64() > artifact.GetProperty("trace").GetProperty("toSeq").GetInt64())
            throw new InvalidOperationException("The artifact does not match its schema.");
    }

    public string Put(JsonElement artifact)
    {
        Validate(artifact);
        var text = JsonSerializer.Serialize(artifact);
        if (events.Redact(text) != text) throw new InvalidOperationException("A credential appeared in an artifact.");
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, hash + ".json"), text, new UTF8Encoding(false));
        return hash;
    }

    public string Read(string hash)
    {
        // The pattern also blocks path separators.
        var path = Path.Combine(folder, hash + ".json");
        if (!HashPattern().IsMatch(hash) || !File.Exists(path)) throw new InvalidOperationException("No artifact has that hash.");
        return File.ReadAllText(path, Encoding.UTF8);
    }
}
