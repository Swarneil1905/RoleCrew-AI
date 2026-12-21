namespace RoleCrew.Engine;

public sealed record ConnectionTarget(string ConnectionId, string Provider, string Endpoint)
{
    public static bool IsLocal(string provider, string endpoint, string model) => Domain.ModelConsent.IsLocal(provider, endpoint, model);
}
public sealed record ModelOverride(string AgentId, string ConnectionId, string Model);
/// <summary>The run-wide default model and per-agent overrides sent with runs.start. All fields are optional.</summary>
public sealed record RunModels(string? ConnectionId = null, string? Model = null, IReadOnlyList<ModelOverride>? Overrides = null, int? MaxRounds = null, string? ModelApproval = null);

/// <summary>Resolves a connection id to the provider and endpoint a dispatch uses.</summary>
public interface IConnectionDirectory
{
    IReadOnlyCollection<string> Ids { get; }
    ConnectionTarget? Find(string connectionId);
}

/// <summary>Default for embedders without a profile: only the seeded local Ollama connection.</summary>
public sealed class LocalConnections : IConnectionDirectory
{
    private static readonly ConnectionTarget Ollama = new("ollama", "ollama", "http://localhost:11434");
    public IReadOnlyCollection<string> Ids { get; } = ["ollama"];
    public ConnectionTarget? Find(string connectionId) => connectionId == "ollama" ? Ollama : null;
}

public sealed class ProfileConnectionDirectory(ProfileConnections connections) : IConnectionDirectory
{
    public IReadOnlyCollection<string> Ids => connections.List().Select(c => c.ConnectionId).ToArray();
    public ConnectionTarget? Find(string connectionId) =>
        connections.List().FirstOrDefault(c => c.ConnectionId == connectionId) is { } c ? new(c.ConnectionId, c.Provider, c.Endpoint) : null;
}
