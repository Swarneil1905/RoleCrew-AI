using RoleCrew.Domain;
using RoleCrew.Registry;

namespace RoleCrew.Engine;

public sealed record LibraryCrew(string CrewId, string Yaml);
public sealed record CrewLaunchMember(string AgentId, string Model)
{
    /// <summary>Null means the seeded Ollama connection, which keeps existing run records and crew hashes unchanged.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Connection { get; init; }
    public bool Writes { get; init; }
    public string? Instructions { get; init; }
    public static string Packet(string text, string? instructions) => string.IsNullOrWhiteSpace(instructions) ? text : instructions + "\n\n" + text;
}
public sealed record CrewLaunch(string Name, AutonomyLevel Autonomy, CrewLaunchMember Lead, IReadOnlyList<CrewLaunchMember> Workers)
{
    public string? CompletionAgent { get; init; }
    public int? MaxRounds { get; init; }
    public long? MaxTokens { get; init; }
    public string? SpeakerSelection { get; init; }
}
public sealed class CrewLibrary(string userHome, string repositoryRoot)
{
    private readonly CrewRegistry registry = new(userHome, repositoryRoot);
    private readonly AgentRegistry agents = new(userHome, repositoryRoot);
    private IReadOnlySet<string> Known(CancellationToken ct) => agents.List(ct).Select(x => x.AgentId).ToHashSet(StringComparer.Ordinal);
    public IReadOnlyList<LibraryCrew> List(CancellationToken ct) => registry.List(ct).Select(x => new LibraryCrew(x.CrewId, x.Yaml)).ToArray();
    public LibraryCrew Get(string id, CancellationToken ct) => new(id, registry.Get(id, ct));
    public long? TokenLimit(string id)
    {
        string yaml;
        try { yaml = registry.Get(id, default); }
        catch (KeyNotFoundException) { return null; }
        var definition = CrewRegistry.Parse(yaml, out _)
            ?? throw new InvalidDataException("The crew file must contain a valid token budget.");
        return definition.MaxTokens;
    }
    /// <summary>Connections crews may name; null skips the check (embedders without a profile).</summary>
    public Func<IReadOnlySet<string>>? KnownConnections { get; init; }
    private IReadOnlySet<string>? Connections() => KnownConnections?.Invoke();

    public CrewLaunch Load(string id, string fallbackModel, CancellationToken ct) =>
        Load(id, "ollama", fallbackModel, null, new LocalConnections(), ct);

    public CrewLaunch Load(string id, string fallbackConnection, string fallbackModel, IReadOnlyList<ModelOverride>? overrides, IConnectionDirectory directory, CancellationToken ct)
    {
        var yaml = registry.Get(id, ct);
        var available = agents.List(ct).ToDictionary(agent => agent.AgentId, StringComparer.Ordinal);
        var errors = registry.Validate(id, yaml, available.Keys.ToHashSet(StringComparer.Ordinal), directory.Ids.ToHashSet(StringComparer.Ordinal));
        if (errors.Count > 0) throw new InvalidDataException($"Crew '{id}' is invalid: {errors[0].Message} {errors[0].Fix}".TrimEnd());
        var crew = CrewRegistry.Parse(yaml, out _)!;
        var crewAgents = crew.Subagents.Prepend(crew.Main).Select(m => m.AgentId).ToHashSet(StringComparer.Ordinal);
        foreach (var unknown in (overrides ?? []).Select(o => o.AgentId).Where(a => !crewAgents.Contains(a)))
            throw new ArgumentException($"'{unknown}' is not an agent in crew '{id}'.");
        CrewLaunchMember Member(CrewMember member)
        {
            if (member.Runtime is "acp" or "codex")
                throw new InvalidDataException($"'{member.AgentId}' uses {member.Runtime}. Choose Ollama to start this local run.");
            // Later sources win: run default, the agent file, the crew file, then the owner's override for this run.
            var (connection, model) = (fallbackConnection, fallbackModel);
            var fromAgent = AgentRegistry.ModelOf(available[member.AgentId]);
            if (fromAgent is not (null or "inherit"))
            {
                var cut = fromAgent.IndexOf(':');
                (connection, model) = cut > 0 && directory.Ids.Contains(fromAgent[..cut]) ? (fromAgent[..cut], fromAgent[(cut + 1)..]) : (connection, fromAgent);
            }
            if (member.Runtime == "ollama") connection = "ollama";
            if (member.Connection != null) connection = member.Connection;
            if (member.Model != null) model = member.Model;
            if (overrides?.FirstOrDefault(o => o.AgentId == member.AgentId) is { } chosen) (connection, model) = (chosen.ConnectionId, chosen.Model);
            if (directory.Find(connection) == null)
                throw new InvalidDataException($"Connection '{connection}' is not set up for '{member.AgentId}'. Add {connection} in Models, or choose another connection.");
            if (model.Length is 0 or > 128 || !char.IsAsciiLetterOrDigit(model[0]) ||
                model.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or ':' or '/' or '-')))
                throw new InvalidDataException($"Choose a valid model for '{member.AgentId}'.");
            return new(member.AgentId, model) { Instructions = member.Instructions, Writes = member.Writer, Connection = connection == "ollama" ? null : connection };
        }
        return new(crew.Name, crew.Autonomy, Member(crew.Main), crew.Subagents.Select(Member).ToArray()) { CompletionAgent = crew.CompletionAgent, MaxRounds = crew.MaxRounds, MaxTokens = crew.MaxTokens, SpeakerSelection = crew.SpeakerSelection };
    }
    public void Save(string id, string yaml, CancellationToken ct) { lock (registry) registry.Save(id, yaml, Known(ct), ct, Connections()); }
    public IReadOnlyList<LibraryDiagnostic> Validate(string id, string yaml, CancellationToken ct) =>
        registry.Validate(id, yaml, Known(ct), Connections()).Select(x => new LibraryDiagnostic(x.Path, x.Line, x.Message, x.Fix)).ToArray();

    public IReadOnlyList<string> RehearsalMembers(string id, string yaml, CancellationToken ct)
    {
        var errors = registry.Validate(id, yaml, Known(ct), Connections());
        if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors.Select(x => x.Path + ": " + x.Message)));
        var crew = CrewRegistry.Parse(yaml, out _)!;
        return crew.Subagents.Prepend(crew.Main).Select(member => member.AgentId).ToArray();
    }
    public void Save(string id, string yaml, CancellationToken ct, bool createOnly, string? expectedYaml)
    {
        lock (registry)
        {
            if (!registry.TrySave(id, yaml, Known(ct), ct, createOnly, expectedYaml, Connections())) throw new LibraryConflictException();
        }
    }

}
