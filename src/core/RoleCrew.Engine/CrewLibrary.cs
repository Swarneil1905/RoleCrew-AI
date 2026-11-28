using RoleCrew.Domain;
using RoleCrew.Registry;

namespace RoleCrew.Engine;

public sealed record LibraryCrew(string CrewId, string Yaml);
public sealed class CrewLibrary(string userHome, string repositoryRoot)
{
    private readonly CrewRegistry registry = new(userHome, repositoryRoot);
    private readonly AgentRegistry agents = new(userHome, repositoryRoot);
    private IReadOnlySet<string> Known(CancellationToken ct) => agents.List(ct).Select(x => x.AgentId).ToHashSet(StringComparer.Ordinal);
    public IReadOnlyList<LibraryCrew> List(CancellationToken ct) => registry.List(ct).Select(x => new LibraryCrew(x.CrewId, x.Yaml)).ToArray();
    public LibraryCrew Get(string id, CancellationToken ct) => new(id, registry.Get(id, ct));
    public AutonomyLevel AutonomyOf(string id, CancellationToken ct) =>
        CrewRegistry.Parse(registry.Get(id, ct), out _)?.Autonomy ?? throw new InvalidDataException("Crew file is invalid: " + id);
    public void Save(string id, string yaml, CancellationToken ct) => registry.Save(id, yaml, Known(ct), ct);
    public IReadOnlyList<LibraryDiagnostic> Validate(string id, string yaml, CancellationToken ct) =>
        registry.Validate(id, yaml, Known(ct)).Select(x => new LibraryDiagnostic(x.Path, x.Line, x.Message, x.Fix)).ToArray();
}
