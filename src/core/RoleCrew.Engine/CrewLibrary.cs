using RoleCrew.Domain;
using RoleCrew.Registry;

namespace RoleCrew.Engine;

public sealed record LibraryCrew(string CrewId, string Yaml);
public sealed record CrewLaunchMember(string AgentId, string Model)
{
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
    public CrewLaunch Load(string id, string fallbackModel, CancellationToken ct)
    {
        var yaml = registry.Get(id, ct);
        var available = agents.List(ct).ToDictionary(agent => agent.AgentId, StringComparer.Ordinal);
        var errors = registry.Validate(id, yaml, available.Keys.ToHashSet(StringComparer.Ordinal));
        if (errors.Count > 0) throw new InvalidDataException($"Crew '{id}' is invalid: {errors[0].Message}");
        var crew = CrewRegistry.Parse(yaml, out _)!;
        CrewLaunchMember Member(CrewMember member)
        {
            if (member.Runtime is "acp" or "codex")
                throw new InvalidDataException($"'{member.AgentId}' uses {member.Runtime}. Choose Ollama to start this local run.");
            var model = AgentRegistry.ModelOf(available[member.AgentId]);
            if (model is null or "inherit") model = fallbackModel;
            if (model.StartsWith("ollama:", StringComparison.Ordinal)) model = model[7..];
            if (model.Length is 0 or > 128 || !char.IsAsciiLetterOrDigit(model[0]) ||
                model.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or ':' or '/' or '-')))
                throw new InvalidDataException($"Choose a valid local model for '{member.AgentId}'.");
            return new(member.AgentId, model) { Instructions = member.Instructions, Writes = member.Writer };
        }
        return new(crew.Name, crew.Autonomy, Member(crew.Main), crew.Subagents.Select(Member).ToArray()) { CompletionAgent = crew.CompletionAgent, MaxRounds = crew.MaxRounds, MaxTokens = crew.MaxTokens, SpeakerSelection = crew.SpeakerSelection };
    }
    public void Save(string id, string yaml, CancellationToken ct) { lock (registry) registry.Save(id, yaml, Known(ct), ct); }
    public IReadOnlyList<LibraryDiagnostic> Validate(string id, string yaml, CancellationToken ct) =>
        registry.Validate(id, yaml, Known(ct)).Select(x => new LibraryDiagnostic(x.Path, x.Line, x.Message, x.Fix)).ToArray();

    public IReadOnlyList<string> RehearsalMembers(string id, string yaml, CancellationToken ct)
    {
        var errors = registry.Validate(id, yaml, Known(ct));
        if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors.Select(x => x.Path + ": " + x.Message)));
        var crew = CrewRegistry.Parse(yaml, out _)!;
        return crew.Subagents.Prepend(crew.Main).Select(member => member.AgentId).ToArray();
    }
    public void Save(string id, string yaml, CancellationToken ct, bool createOnly, string? expectedYaml)
    {
        lock (registry)
        {
            if (!registry.TrySave(id, yaml, Known(ct), ct, createOnly, expectedYaml)) throw new LibraryConflictException();
        }
    }

}
