using RoleCrew.Domain;

namespace RoleCrew.Runtimes.Fake;

// Holds a disposable lead turn open for the host's stdio preflight, without calling a model.
public sealed class CrewTransportProbe : IAgentRuntime
{
    private readonly FakeRuntime fixture = new(new Dictionary<string, string> { ["lead"] = "turns: [[{delayMs: 30000}, {text: done}]]" },
        TimeProvider.System, () => Guid.NewGuid().ToString("N"));
    private readonly TaskCompletionSource<McpServerSpec> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task<McpServerSpec> Server => ready.Task;
    public RuntimeKind Kind => RuntimeKind.CodexAppServer;
    public Task<RuntimeProbe> ProbeAsync(CancellationToken ct) => fixture.ProbeAsync(ct);
    public Task<IAgentSession> StartSessionAsync(SessionStart start, CancellationToken ct)
    {
        ready.SetResult(start.Mcp ?? throw new InvalidOperationException("Missing CLI tool server."));
        return fixture.StartSessionAsync(start, ct);
    }
}
