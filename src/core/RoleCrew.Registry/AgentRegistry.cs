using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Schema;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace RoleCrew.Registry;

public sealed record AgentDefinition(string AgentId, string Markdown)
{
    // Where the winning file lives: builtin (shipped templates), user (home folder) or repo (the workspace).
    public string Scope { get; init; } = "user";
}
public sealed record AgentDiagnostic(string Path, long? Line, string Message, string Fix);

/// <summary>File-backed definitions only; imported metadata is never executed.</summary>
public sealed class AgentRegistry(string userHome, string repositoryRoot)
{
    private const int MaxBytes = 256 * 1024;
    private static readonly Regex Identifier = new("^[a-z0-9][a-z0-9-]{0,63}\\z", RegexOptions.CultureInvariant);
    private static readonly JsonSchema Schema = JsonSchema.FromText("""
        {"$schema":"https://json-schema.org/draft/2020-12/schema","type":"object",
         "required":["name","description"],"properties":{
          "name":{"type":"string","pattern":"^[a-z0-9][a-z0-9-]{0,63}\\z"},
          "description":{"type":"string","minLength":1},
          "model":{"type":"string","minLength":1},
          "tools":{"oneOf":[{"type":"string"},{"type":"array","items":{"type":"string"}}]},
          "disallowedTools":{"oneOf":[{"type":"string"},{"type":"array","items":{"type":"string"}}]},
          "maxTurns":{"type":"integer","minimum":1},
          "skills":{"type":"array","items":{"type":"string"}}
         },"additionalProperties":true}
        """, new BuildOptions { SchemaRegistry = new SchemaRegistry() });
    private readonly string home = Path.GetFullPath(userHome);
    private readonly string repo = Path.GetFullPath(repositoryRoot);

    public IReadOnlyList<AgentDiagnostic> Validate(string id, string markdown)
    {
        var errors = new List<AgentDiagnostic>();
        if (!Identifier.IsMatch(id)) errors.Add(new("/agentId", null, "Invalid agent identifier.", "Use 1–64 lowercase letters, digits or hyphens, beginning with a letter or digit."));
        Parse(markdown, errors, out var name);
        if (name != null && name != id) errors.Add(new("/name", 2, "Name does not match agentId.", "Use the frontmatter name as agentId."));
        return errors;
    }

    public static string? ModelOf(AgentDefinition agent)
    {
        var errors = new List<AgentDiagnostic>();
        var model = Parse(agent.Markdown, errors, out var name);
        if (errors.Count != 0 || name != agent.AgentId)
            throw new InvalidDataException($"Agent '{agent.AgentId}' has an invalid definition.");
        return model;
    }

    private static string? Parse(string markdown, List<AgentDiagnostic> errors, out string? name)
    {
        name = null;
        if (Encoding.UTF8.GetByteCount(markdown) > MaxBytes)
        {
            errors.Add(new("/markdown", null, "Definition exceeds 256 KiB.", "Shorten the definition.")); return null;
        }
        var lines = markdown.TrimStart('\uFEFF').Replace("\r\n", "\n").Split('\n');
        var end = Array.FindIndex(lines, 1, x => x == "---");
        if (lines[0] != "---" || end < 0)
        {
            errors.Add(new("/frontmatter", 1, "Missing YAML frontmatter delimiters.", "Start with --- and close YAML with another --- line.")); return null;
        }
        try
        {
            // Reject aliases before representation-model expansion and bound parser work.
            var parser = new Parser(new StringReader(string.Join('\n', lines[1..end])));
            var depth = 0;
            var nodes = 0;
            while (parser.MoveNext())
            {
                if (++nodes > 4096) throw new ArgumentException("YAML exceeds 4096 nodes.");
                if (parser.Current is YamlDotNet.Core.Events.AnchorAlias) throw new ArgumentException("YAML aliases are not supported.");
                if (parser.Current is YamlDotNet.Core.Events.MappingStart or YamlDotNet.Core.Events.SequenceStart)
                    if (++depth > 16) throw new ArgumentException("YAML nesting exceeds 16 levels.");
                if (parser.Current is YamlDotNet.Core.Events.MappingEnd or YamlDotNet.Core.Events.SequenceEnd) depth--;
            }
            var yaml = new YamlStream();
            yaml.Load(new StringReader(string.Join('\n', lines[1..end])));
            if (yaml.Documents.Count != 1) throw new ArgumentException("Use exactly one YAML mapping.");
            var json = ConvertNode(yaml.Documents[0].RootNode, 0);
            var result = Schema.Evaluate(JsonSerializer.SerializeToElement(json), new EvaluationOptions { OutputFormat = OutputFormat.List });
            void Collect(EvaluationResults evaluation)
            {
                if (evaluation.Errors != null)
                    foreach (var error in evaluation.Errors)
                        errors.Add(new(evaluation.InstanceLocation.ToString() is { Length: > 0 } path ? path : "/frontmatter", 2,
                            error.Value, "Set the field to the type and constraints required by the agent schema (name and description are required)."));
                foreach (var detail in evaluation.Details ?? []) Collect(detail);
            }
            if (!result.IsValid) Collect(result);
            if (json is JsonObject obj && obj["name"] is JsonValue value && value.TryGetValue<string>(out var text)) name = text;
            if (result.IsValid) return json?["model"]?.GetValue<string>();
        }
        catch (YamlException ex) { errors.Add(new("/frontmatter", ex.Start.Line + 2, "Invalid YAML: " + ex.Message, "Correct the YAML syntax and remove duplicate keys or aliases.")); }
        catch (ArgumentException ex) { errors.Add(new("/frontmatter", 2, ex.Message, "Use a YAML mapping with unique string keys and nesting at most 16 levels.")); }
        return null;
    }

    internal static JsonNode? ConvertNode(YamlNode node, int depth)
    {
        if (depth > 16) throw new ArgumentException("YAML nesting exceeds 16 levels.");
        if (node is YamlMappingNode map)
        {
            var obj = new JsonObject();
            foreach (var pair in map.Children)
            {
                if (pair.Key is not YamlScalarNode { Value: { } key }) throw new ArgumentException("YAML keys must be strings.");
                obj.Add(key, ConvertNode(pair.Value, depth + 1));
            }
            return obj;
        }
        if (node is YamlSequenceNode sequence) return new JsonArray(sequence.Children.Select(x => ConvertNode(x, depth + 1)).ToArray());
        var scalar = (YamlScalarNode)node;
        if (scalar.Style == ScalarStyle.Plain)
        {
            if (scalar.Value is "null" or "~" or null) return null;
            if (bool.TryParse(scalar.Value, out var boolean)) return JsonValue.Create(boolean);
            if (decimal.TryParse(scalar.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number)) return JsonValue.Create(number);
        }
        return JsonValue.Create(scalar.Value ?? "");
    }

    // Project scope wins over user scope; RoleCrew wins over Claude within a scope.
    private IEnumerable<string> Folders() => new[] { Path.Combine(AppContext.BaseDirectory, "Templates", "agents"), Path.Combine(home, ".claude", "agents"), Path.Combine(home, ".rolecrew", "agents"), Path.Combine(repo, ".claude", "agents"), Path.Combine(repo, ".rolecrew", "agents") };
    private Dictionary<string, (AgentDefinition Definition, string File)> Load(CancellationToken ct)
    {
        var result = new Dictionary<string, (AgentDefinition, string)>(StringComparer.Ordinal);
        var count = 0;
        foreach (var folder in Folders())
        {
            CheckLinks(folder);
            if (!Directory.Exists(folder)) continue;
            var paths = Directory.EnumerateFiles(folder, "*.md").Take(1025).ToArray();
            if (paths.Length > 1024 || (folder != Path.Combine(AppContext.BaseDirectory, "Templates", "agents") && (count += paths.Length) > 1024)) throw new IOException("Agent library exceeds 1024 files.");
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var path in paths.Order(StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                CheckLinks(path);
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                var bytes = new byte[MaxBytes + 1];
                var length = 0; int read;
                while (length < bytes.Length && (read = stream.Read(bytes, length, bytes.Length - length)) > 0) length += read;
                if (length > MaxBytes) throw new IOException($"Agent file exceeds 256 KiB: {path}");
                var markdown = new UTF8Encoding(false, true).GetString(bytes, 0, length);
                var errors = new List<AgentDiagnostic>();
                Parse(markdown, errors, out var name);
                // Keep malformed definitions editable; callers obtain field errors through Validate.
                if (name == null || !Identifier.IsMatch(name)) name = Path.GetFileNameWithoutExtension(path);
                if (!Identifier.IsMatch(name)) continue;
                if (!names.Add(name)) continue; // First ordinal filename wins within a folder.
                var scope = folder.StartsWith(repo, StringComparison.OrdinalIgnoreCase) ? "repo"
                    : folder == Path.Combine(AppContext.BaseDirectory, "Templates", "agents") ? "builtin" : "user";
                result[name] = (new(name, markdown) { Scope = scope }, path);
            }
        }
        return result;
    }

    public IReadOnlyList<AgentDefinition> List(CancellationToken ct) => Load(ct).Values.Select(x => x.Definition).OrderBy(x => x.AgentId, StringComparer.Ordinal).ToArray();
    public AgentDefinition Get(string id, CancellationToken ct) => Load(ct).TryGetValue(id, out var entry) ? entry.Definition : throw new KeyNotFoundException("Agent not found: " + id);
    public void Save(string id, string markdown, CancellationToken ct) => TrySave(id, markdown, ct);

    public bool TrySave(string id, string markdown, CancellationToken ct, bool createOnly = false)
    {
        ct.ThrowIfCancellationRequested();
        var errors = Validate(id, markdown);
        if (errors.Count != 0) throw new ArgumentException(string.Join("; ", errors.Select(x => x.Path + ": " + x.Message)));
        var existing = Load(ct);
        var folder = Path.Combine(home, ".rolecrew", "agents");
        string path;
        var replacing = false;
        if (existing.TryGetValue(id, out var entry))
        {
            if (createOnly) return false;
            var existingFolder = Path.GetDirectoryName(entry.File)!;
            if (existingFolder == Path.Combine(repo, ".claude", "agents") || existingFolder == Path.Combine(repo, ".rolecrew", "agents")) folder = Path.Combine(repo, ".rolecrew", "agents");
            replacing = existingFolder == folder;
            path = replacing ? entry.File : Path.Combine(folder, id + ".md");
        }
        else path = Path.Combine(folder, id + ".md");
        if (!replacing && File.Exists(path)) path = Path.Combine(folder, id + "-" + Guid.NewGuid().ToString("N") + ".md");
        CheckLinks(folder);
        Directory.CreateDirectory(folder);
        CheckLinks(path);
        var temporary = Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.UTF8.GetBytes(markdown)); stream.Flush(true);
            }
            ct.ThrowIfCancellationRequested();
            CheckLinks(path);
            File.Move(temporary, path, replacing);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return true;
    }

    private static void CheckLinks(string path)
    {
        for (var current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked agent paths are not supported: " + current);
    }
}
