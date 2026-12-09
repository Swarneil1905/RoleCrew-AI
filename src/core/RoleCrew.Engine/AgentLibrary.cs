using RoleCrew.Registry;

namespace RoleCrew.Engine;

public sealed record LibraryAgent(string AgentId, string Markdown, string Scope = "user");
public sealed record LibraryDiagnostic(string Path, long? Line, string Message, string Fix);
public sealed class AgentLibrary(string userHome, string repositoryRoot)
{
    private readonly AgentRegistry registry = new(userHome, repositoryRoot);
    public IReadOnlyList<LibraryAgent> List(CancellationToken ct) => registry.List(ct).Select(x => new LibraryAgent(x.AgentId, x.Markdown, x.Scope)).ToArray();
    // The model line of an agent file. A file with an invalid definition has none, so one bad file cannot fail the catalog.
    public string? ModelOf(LibraryAgent agent)
    {
        try { return AgentRegistry.ModelOf(new AgentDefinition(agent.AgentId, agent.Markdown)); } catch (InvalidDataException) { return null; }
    }
    public LibraryAgent Get(string id, CancellationToken ct) { var agent = registry.Get(id, ct); return new(agent.AgentId, agent.Markdown, agent.Scope); }
    public void Save(string id, string markdown, CancellationToken ct, bool createOnly = false)
    {
        lock (registry)
        {
            if (!registry.TrySave(id, markdown, ct, createOnly)) throw new LibraryConflictException();
        }
    }
    public IReadOnlyList<LibraryDiagnostic> Validate(string id, string markdown) => registry.Validate(id, markdown).Select(x => new LibraryDiagnostic(x.Path, x.Line, x.Message, x.Fix)).ToArray();
}
