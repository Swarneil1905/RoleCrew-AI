using System.Text.Json;
using RoleCrew.Domain;

namespace RoleCrew.Runtimes;

public interface IAgentRuntime
{
    RuntimeKind Kind { get; }
    Task<RuntimeProbe> ProbeAsync(CancellationToken ct);
    Task<IAgentSession> StartSessionAsync(SessionStart start, CancellationToken ct);
}

public interface IAgentSession : IAsyncDisposable
{
    IAsyncEnumerable<RuntimeEvent> SendAsync(TurnInput input, CancellationToken ct);
    Task RespondAsync(string requestId, ApprovalDecision decision, CancellationToken ct);
    Task CancelAsync(CancellationToken ct);
}

public enum PermissionKind { Write, Command, Spawn, Budget, EveryStep }
public enum ApprovalDecision { Approve, Reject }
public enum StopReason { Completed, Cancelled, Denied, Failed }
public sealed record RuntimeProbe(bool Available, string? Version = null);
public sealed record SessionStart(string AgentId);
public sealed record TurnInput(string TurnId, string Text);

public abstract record RuntimeEvent;
public sealed record TextDelta(string MessageId, string Text) : RuntimeEvent;
public sealed record ToolCallStarted(string ToolCallId, string Name, JsonElement Args) : RuntimeEvent;
public sealed record ToolCallCompleted(string ToolCallId, bool Ok, JsonElement? Result) : RuntimeEvent
{
    public string? TerminalText { get; init; }
}
public sealed record PermissionRequested(string RequestId, PermissionKind Kind, string Detail, IReadOnlyList<string> Paths) : RuntimeEvent;
public record FilePatch(string Path, int Added, int Removed, string State) : RuntimeEvent
{
    public string? ProposalId { get; init; }
    public string? Patch { get; init; }
}
public sealed record FileChanged(string Path, int Added, int Removed) : FilePatch(Path, Added, Removed, "applied");
public sealed record Usage(int? TokensIn, int? TokensOut, decimal? ReportedUsd, string? ReportedModel) : RuntimeEvent;
public sealed record TurnEnded(StopReason Reason, string? ErrorCode = null) : RuntimeEvent;
