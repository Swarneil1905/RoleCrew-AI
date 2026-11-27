using RoleCrew.Domain;

namespace RoleCrew.Runtimes.Fake;

public sealed class FakeRuntime : IAgentRuntime
{
    private readonly Dictionary<string, IReadOnlyList<List<Step>>> scripts;
    private readonly TimeProvider clock;
    private readonly Func<string> nextId;

    public FakeRuntime(IReadOnlyDictionary<string, string> agentScripts, TimeProvider clock, Func<string> nextId)
    {
        ArgumentNullException.ThrowIfNull(agentScripts);
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.nextId = nextId ?? throw new ArgumentNullException(nameof(nextId));
        scripts = agentScripts.ToDictionary(pair => pair.Key, pair => FakeScript.Parse(pair.Value), StringComparer.Ordinal);
    }

    public RuntimeKind Kind => RuntimeKind.Fake;

    public Task<RuntimeProbe> ProbeAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new RuntimeProbe(true));
    }

    public Task<IAgentSession> StartSessionAsync(SessionStart start, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!scripts.TryGetValue(start.AgentId, out var turns))
            throw new ArgumentException("No fixture for this agent.", nameof(start));
        return Task.FromResult<IAgentSession>(new FakeSession(turns, clock, nextId));
    }
}
