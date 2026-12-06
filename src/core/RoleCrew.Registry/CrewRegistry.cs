using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Schema;
using RoleCrew.Domain;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace RoleCrew.Registry;

public sealed record CrewMember(string AgentId, bool Writer, string Worktree)
{
    public string? Runtime { get; init; }
    public string? Instructions { get; init; }
    /// <summary>Provider connection for a <c>model</c> member; <c>ollama</c> members use the seeded Ollama connection.</summary>
    public string? Connection { get; init; }
    public string? Model { get; init; }
    public decimal? BudgetUsd { get; init; }
    public long? BudgetTokens { get; init; }
    public int? MaxTurns { get; init; }
    /// <summary>Overrides the crew autonomy for this member. Saved and validated; runs do not apply it yet.</summary>
    public AutonomyLevel? AskBefore { get; init; }
}
public sealed record CrewDefinition(string Name, string Mode, AutonomyLevel Autonomy, CrewMember Main, IReadOnlyList<CrewMember> Subagents)
{
    public string? CompletionAgent { get; init; }
    public int? MaxRounds { get; init; }
    public long? MaxTokens { get; init; }
    public string? SpeakerSelection { get; init; }
    public decimal? BudgetUsd { get; init; }
    public IReadOnlyList<string> Checks { get; init; } = [];
}

/// <summary>File-backed crew definitions (YAML). Parsing and validation start nothing.</summary>
public sealed class CrewRegistry(string userHome, string repositoryRoot)
{
    private const int MaxBytes = 256 * 1024;
    private static readonly Regex Identifier = new("^[a-z0-9][a-z0-9-]{0,63}\\z", RegexOptions.CultureInvariant);
    private const string Member = """
        {"type":"object","required":["agent"],"additionalProperties":false,"properties":{
          "agent":{"type":"string","pattern":"^[a-z0-9][a-z0-9-]{0,63}\\z"},
          "runtime":{"enum":["ollama","model","acp","codex"]},
          "connection":{"type":"string","pattern":"^[a-z0-9][a-z0-9-]{0,63}\\z"},
          "model":{"type":"string","minLength":1,"maxLength":128},
          "instructions":{"type":"string","maxLength":16000},
          "access":{"enum":["read","write"]},
          "worktree":{"type":"string","pattern":"^[a-z0-9][a-z0-9-]{0,63}\\z"},
          "budgetUsd":{"type":"number","minimum":0,"maximum":100000},
          "budgetTokens":{"type":"integer","minimum":1,"maximum":9007199254740991},
          "maxTurns":{"type":"integer","minimum":1,"maximum":200},
          "askBefore":{"enum":["watch-only","approve-key-steps","approve-everything"]}}}
        """;
    private static readonly JsonSchema Schema = JsonSchema.FromText("""
        {"$schema":"https://json-schema.org/draft/2020-12/schema","type":"object","additionalProperties":false,
         "required":["name","mode","main","subagents"],"properties":{
          "name":{"type":"string","pattern":"^[a-z0-9][a-z0-9-]{0,63}\\z"},
          "mode":{"enum":["delegation","huddle"]},
          "speakerSelection":{"enum":["round-robin","rule-based","model-selected"]},
          "completionAgent":{"type":"string","pattern":"^[a-z0-9][a-z0-9-]{0,63}\\z"},
          "maxRounds":{"type":"integer","minimum":1,"maximum":100},
          "maxTokens":{"type":"integer","minimum":1,"maximum":9007199254740991},
          "budgetUsd":{"type":"number","minimum":0,"maximum":100000},
          "checks":{"type":"array","maxItems":20,"items":{"type":"string","minLength":1,"maxLength":200}},
          "autonomy":{"enum":["watch-only","approve-key-steps","approve-everything"]},
          "main":$m,
          "subagents":{"type":"array","minItems":1,"maxItems":64,"items":$m}}}
        """.Replace("$m", Member), new BuildOptions { SchemaRegistry = new SchemaRegistry() });
    private readonly string home = Path.GetFullPath(userHome);
    private readonly string repo = Path.GetFullPath(repositoryRoot);

    public IReadOnlyList<AgentDiagnostic> Validate(string id, string yaml, IReadOnlySet<string>? knownAgents = null, IReadOnlySet<string>? knownConnections = null)
    {
        var errors = new List<AgentDiagnostic>();
        if (!Identifier.IsMatch(id)) errors.Add(new("/crewId", null, "Invalid crew identifier.", "Use 1–64 lowercase letters, digits or hyphens, beginning with a letter or digit."));
        var crew = Parse(yaml, out var parseErrors);
        errors.AddRange(parseErrors);
        if (crew == null) return errors;
        if (crew.Name != id) errors.Add(new("/name", null, "Name does not match crewId.", "Use the crew name as crewId."));
        var members = crew.Subagents.Prepend(crew.Main).ToArray();
        foreach (var dup in members.GroupBy(x => x.AgentId).Where(x => x.Count() > 1))
            errors.Add(new("/subagents", null, $"Agent '{dup.Key}' appears more than once.", "List each agent once, as the main agent or as one subagent."));
        // Every worktree a member names needs exactly one writer, so a worktree of readers only is also an error.
        // Each message names the field and the fix, and its path points at the field to change.
        string At(CrewMember m, string field) => (m == crew.Main ? "/main/" : "/subagents/" + (Array.IndexOf(members, m) - 1) + "/") + field;
        foreach (var tree in members.GroupBy(x => x.Worktree))
        {
            var writers = tree.Where(x => x.Writer).ToArray();
            if (writers.Length == 1) continue;
            if (writers.Length == 0)
                errors.Add(new(At(tree.First(), "access"), null, $"Worktree '{tree.Key}' has no writer.",
                    $"Set {tree.First().AgentId} to Write, or move its agents to a worktree that has a writer."));
            else
                errors.Add(new(At(writers[1], "access"), null,
                    $"{(writers.Length == 2 ? "Two" : writers.Length.ToString())} agents can write worktree '{tree.Key}': {string.Join(", ", writers.Select(x => x.AgentId))}.",
                    $"Set {string.Join(" and ", writers.Skip(1).Select(x => x.AgentId))} to Read only, or give each writer its own worktree."));
        }
        if (knownAgents != null)
            foreach (var missing in members.Select(x => x.AgentId).Where(x => !knownAgents.Contains(x)).Distinct())
                errors.Add(new(At(members.First(m => m.AgentId == missing), "agent"), null, $"Agent '{missing}' is not in the agent library.", "Create the agent first or pick an existing one."));
        foreach (var member in members)
        {
            if (member.Runtime is "acp" or "codex" && (member.Connection != null || member.Model != null))
                errors.Add(new(At(member, "runtime"), null, $"'{member.AgentId}' names a connection or model but uses {member.Runtime}.", "Set runtime: model, or remove connection and model."));
            if (member.Runtime == "ollama" && member.Connection is not (null or "ollama"))
                errors.Add(new(At(member, "runtime"), null, $"'{member.AgentId}' uses runtime ollama with connection '{member.Connection}'.", "Set runtime: model to use another connection."));
        }
        foreach (var member in members)
        {
            if (member.Runtime == "model" && (member.Connection == null || member.Model == null))
                errors.Add(new(At(member, "model"), null, $"'{member.AgentId}' uses a cloud model but no model is chosen.", "Choose a model, or set the runtime to Ollama."));
            if (member.BudgetUsd is { } usd && crew.BudgetUsd is { } crewUsd && usd > crewUsd)
                errors.Add(new(At(member, "budgetUsd"), null, $"'{member.AgentId}' has a budget per run of ${usd}, above the crew budget of ${crewUsd}.",
                    $"Lower it to ${crewUsd} or less, or raise the crew budget."));
            if (member.BudgetTokens is { } tokens && crew.MaxTokens is { } crewTokens && tokens > crewTokens)
                errors.Add(new(At(member, "budgetTokens"), null, $"'{member.AgentId}' has a token budget of {tokens}, above the crew token budget of {crewTokens}.",
                    $"Lower it to {crewTokens} or less, or raise the crew token budget."));
        }
        // A missing connection is named with the place to fix it, so the owner is never told only that a crew is invalid.
        if (knownConnections != null)
            foreach (var missing in members.Select(x => x.Connection ?? (x.Runtime is "ollama" ? "ollama" : null)).OfType<string>().Where(x => !knownConnections.Contains(x)).Distinct())
                errors.Add(new(At(members.First(m => (m.Connection ?? (m.Runtime is "ollama" ? "ollama" : null)) == missing), "model"), null, $"Connection '{missing}' is not set up.", $"Add {missing} in Models, or choose a connection that is set up."));
        return errors;
    }

    /// <summary>Returns null with diagnostics when the YAML is unsafe or does not match the crew schema.</summary>
    public static CrewDefinition? Parse(string yaml, out List<AgentDiagnostic> errors)
    {
        errors = [];
        if (Encoding.UTF8.GetByteCount(yaml) > MaxBytes)
        {
            errors.Add(new("/yaml", null, "Crew file exceeds 256 KiB.", "Shorten the crew file.")); return null;
        }
        try
        {
            var text = yaml.TrimStart('﻿');
            // Reject aliases before representation-model expansion and bound parser work.
            var parser = new Parser(new StringReader(text));
            var depth = 0; var nodes = 0;
            while (parser.MoveNext())
            {
                if (++nodes > 4096) throw new ArgumentException("YAML exceeds 4096 nodes.");
                if (parser.Current is YamlDotNet.Core.Events.AnchorAlias) throw new ArgumentException("YAML aliases are not supported.");
                if (parser.Current is YamlDotNet.Core.Events.MappingStart or YamlDotNet.Core.Events.SequenceStart)
                    if (++depth > 16) throw new ArgumentException("YAML nesting exceeds 16 levels.");
                if (parser.Current is YamlDotNet.Core.Events.MappingEnd or YamlDotNet.Core.Events.SequenceEnd) depth--;
            }
            var stream = new YamlStream();
            stream.Load(new StringReader(text));
            if (stream.Documents.Count != 1) throw new ArgumentException("Use exactly one YAML mapping.");
            var json = AgentRegistry.ConvertNode(stream.Documents[0].RootNode, 0);
            var result = Schema.Evaluate(JsonSerializer.SerializeToElement(json), new EvaluationOptions { OutputFormat = OutputFormat.List });
            if (!result.IsValid)
            {
                var found = new List<AgentDiagnostic>();
                void Collect(EvaluationResults evaluation)
                {
                    if (evaluation.Errors != null)
                        foreach (var error in evaluation.Errors)
                            found.Add(new(evaluation.InstanceLocation.ToString() is { Length: > 0 } path ? path : "/yaml", null, error.Value,
                                "Use the crew format: name, mode (delegation or huddle), optional autonomy, main and subagents with agent, access and worktree."));
                    foreach (var detail in evaluation.Details ?? []) Collect(detail);
                }
                Collect(result);
                errors.AddRange(found.Count > 0 ? found : [new("/yaml", null, "Crew file does not match the crew schema.", "Check required fields and allowed values.")]);
                return null;
            }
            var obj = (JsonObject)json!;
            var level = obj["autonomy"]?.GetValue<string>() switch
            {
                "watch-only" => AutonomyLevel.WatchOnly,
                "approve-everything" => AutonomyLevel.ApproveEverything,
                _ => AutonomyLevel.ApproveKeySteps,
            };
            static CrewMember ToMember(JsonNode? node) => new(node!["agent"]!.GetValue<string>(), node["access"]?.GetValue<string>() == "write", node["worktree"]?.GetValue<string>() ?? "main")
            {
                Runtime = node["runtime"]?.GetValue<string>(),
                Instructions = node["instructions"]?.GetValue<string>(),
                Connection = node["connection"]?.GetValue<string>(),
                Model = node["model"]?.GetValue<string>(),
                BudgetUsd = node["budgetUsd"]?.GetValue<decimal>(),
                BudgetTokens = (long?)node["budgetTokens"]?.GetValue<decimal>(),
                MaxTurns = (int?)node["maxTurns"]?.GetValue<decimal>(),
                AskBefore = node["askBefore"]?.GetValue<string>() switch
                { "watch-only" => AutonomyLevel.WatchOnly, "approve-key-steps" => AutonomyLevel.ApproveKeySteps, "approve-everything" => AutonomyLevel.ApproveEverything, _ => null }
            };
            var strategy = obj["speakerSelection"]?.GetValue<string>();
            var mode = obj["mode"]!.GetValue<string>();
            if (obj["maxRounds"] != null && mode != "huddle")
            {
                errors.Add(new("/maxRounds", null, "Maximum rounds requires a huddle.", "Set mode to huddle or remove maxRounds."));
                return null;
            }
            if (strategy != null && mode != "huddle")
            {
                errors.Add(new("/speakerSelection", null, "Speaker selection requires a huddle.", "Set mode to huddle or remove speakerSelection."));
                return null;
            }
            var main = ToMember(obj["main"]);
            var workers = obj["subagents"]!.AsArray().Select(ToMember).ToArray();
            var completionAgent = obj["completionAgent"]?.GetValue<string>();
            if (completionAgent != null && (mode != "huddle" || !workers.Prepend(main).Any(member => member.AgentId == completionAgent)))
            {
                errors.Add(new("/completionAgent", null, "Choose a huddle member to complete the discussion.",
                    "In huddle mode, use the ID of a member on this roster or remove completionAgent."));
                return null;
            }
            return new(obj["name"]!.GetValue<string>(), mode, level, main, workers)
                { CompletionAgent = completionAgent, MaxRounds = (int?)obj["maxRounds"]?.GetValue<decimal>(), MaxTokens = (long?)obj["maxTokens"]?.GetValue<decimal>(), BudgetUsd = obj["budgetUsd"]?.GetValue<decimal>(),
                  Checks = obj["checks"]?.AsArray().Select(x => x!.GetValue<string>()).ToArray() ?? [], SpeakerSelection = mode == "huddle" ? strategy ?? "round-robin" : null };
        }
        catch (YamlException ex) { errors.Add(new("/yaml", ex.Start.Line, "Invalid YAML: " + ex.Message, "Correct the YAML syntax and remove duplicate keys or aliases.")); }
        catch (ArgumentException ex) { errors.Add(new("/yaml", null, ex.Message, "Use a YAML mapping with unique string keys and nesting at most 16 levels.")); }
        return null;
    }

    // Project scope wins over user scope.
    private IEnumerable<string> Folders() => [Path.Combine(AppContext.BaseDirectory, "Templates", "crews"), Path.Combine(home, ".rolecrew", "crews"), Path.Combine(repo, ".rolecrew", "crews")];

    private Dictionary<string, (string Yaml, string File)> Load(CancellationToken ct)
    {
        var result = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        var count = 0;
        foreach (var folder in Folders())
        {
            CheckLinks(folder);
            if (!Directory.Exists(folder)) continue;
            var paths = Directory.EnumerateFiles(folder, "*.yaml").Take(1025).ToArray();
            if (paths.Length > 1024 || (folder != Path.Combine(AppContext.BaseDirectory, "Templates", "crews") && (count += paths.Length) > 1024)) throw new IOException("Crew library exceeds 1024 files.");
            foreach (var path in paths.Order(StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                var id = Path.GetFileNameWithoutExtension(path);
                if (!Identifier.IsMatch(id)) continue;
                CheckLinks(path);
                if (new FileInfo(path).Length > MaxBytes) throw new IOException($"Crew file exceeds 256 KiB: {path}");
                result[id] = (new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)), path);
            }
        }
        return result;
    }

    public IReadOnlyList<(string CrewId, string Yaml)> List(CancellationToken ct) => Load(ct).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => (x.Key, x.Value.Yaml)).ToArray();
    public string Get(string id, CancellationToken ct) => Load(ct).TryGetValue(id, out var entry) ? entry.Yaml : throw new KeyNotFoundException("Crew not found: " + id);

    public void Save(string id, string yaml, IReadOnlySet<string>? knownAgents, CancellationToken ct, IReadOnlySet<string>? knownConnections = null) => TrySave(id, yaml, knownAgents, ct, knownConnections: knownConnections);

    public bool TrySave(string id, string yaml, IReadOnlySet<string>? knownAgents, CancellationToken ct, bool createOnly = false, string? expectedYaml = null, IReadOnlySet<string>? knownConnections = null)
    {
        ct.ThrowIfCancellationRequested();
        var errors = Validate(id, yaml, knownAgents, knownConnections);
        if (errors.Count != 0) throw new ArgumentException(string.Join("; ", errors.Select(x => x.Path + ": " + x.Message)));
        var exists = Load(ct).TryGetValue(id, out var entry);
        if (createOnly && exists) return false;
        if (!createOnly && expectedYaml != null && (!exists || entry.Yaml != expectedYaml))
            return false;
        var customFile = exists && Path.GetDirectoryName(entry.File) != Path.Combine(AppContext.BaseDirectory, "Templates", "crews");
        var path = customFile ? entry.File : Path.Combine(home, ".rolecrew", "crews", id + ".yaml");
        var folder = Path.GetDirectoryName(path)!;
        CheckLinks(folder);
        Directory.CreateDirectory(folder);
        CheckLinks(path);
        var temporary = Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.UTF8.GetBytes(yaml)); stream.Flush(true);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temporary, path, customFile);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return true;
    }

    private static void CheckLinks(string path)
    {
        for (var current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked crew paths are not supported: " + current);
    }
}
