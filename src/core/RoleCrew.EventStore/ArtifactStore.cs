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

    [GeneratedRegex("^[0-9a-f]{64}\\z")] private static partial Regex HashPattern();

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
        // Screen decoded names and values: JSON escapes must not hide a credential from the redactor.
        Screen(artifact);
        var text = JsonSerializer.Serialize(artifact);
        var bytes = new UTF8Encoding(false).GetBytes(text);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var target = Path.Combine(folder, hash + ".json");
        Directory.CreateDirectory(folder);
        foreach (var stale in Directory.EnumerateFiles(folder, "*.tmp"))
        {
            try { if (File.GetLastWriteTimeUtc(stale) < DateTime.UtcNow.AddHours(-1)) File.Delete(stale); }
            catch (IOException) { /* Best effort: another writer may own it. */ }
        }
        if (File.Exists(target) && VerifiedBytes(target, hash) != null) return hash;
        // Publish atomically so a crash never leaves a partial file under a hash name.
        var temp = Path.Combine(folder, hash + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(temp, target, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        return hash;
    }

    private void Screen(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String: Check(value.GetString()!); break;
            case JsonValueKind.Array: foreach (var item in value.EnumerateArray()) Screen(item); break;
            case JsonValueKind.Object:
                foreach (var property in value.EnumerateObject()) { Check(property.Name); Screen(property.Value); }
                break;
        }
        void Check(string text)
        {
            if (events.Redact(text) != text) throw new InvalidOperationException("A credential appeared in an artifact.");
        }
    }

    private static byte[]? VerifiedBytes(string path, string hash)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            return Convert.ToHexStringLower(SHA256.HashData(bytes)) == hash ? bytes : null;
        }
        catch (IOException) { return null; }
    }

    // Content for forwarding to another agent: verified, schema-valid and screened with the current secrets.
    public string ReadForForward(string hash)
    {
        var content = Read(hash);
        using var parsed = JsonDocument.Parse(content);
        Validate(parsed.RootElement);
        Screen(parsed.RootElement);
        return content;
    }

    public string Read(string hash)
    {
        if (!HashPattern().IsMatch(hash)) throw new ArtifactIntegrityException("The artifact name is not a content hash.");
        var path = Path.Combine(folder, hash + ".json");
        if (!File.Exists(path)) throw new InvalidOperationException("No artifact has that hash.");
        var bytes = VerifiedBytes(path, hash) ?? throw new ArtifactIntegrityException("The stored artifact no longer matches its hash.");
        return Encoding.UTF8.GetString(bytes);
    }
}

// The stored file is missing, truncated or modified. No content is returned.
public sealed class ArtifactIntegrityException(string message) : InvalidOperationException(message);
