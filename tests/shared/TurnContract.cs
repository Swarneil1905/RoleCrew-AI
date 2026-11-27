using RoleCrew.Runtimes;

// Shared by the HTTP, scripted, and CLI wire-replay suites. Each suite also
// asserts its expected text, usage values and outcome against its own fixture.
internal static class TurnContract
{
    internal static void Verify(IReadOnlyList<RuntimeEvent> events, StopReason outcome)
    {
        if (events.Count < 2 || events[^1] is not TurnEnded end || end.Reason != outcome ||
            events[^2] is not Usage usage || events.Count(e => e is TurnEnded) != 1 ||
            events.Count(e => e is Usage) != 1)
            throw new InvalidOperationException("A turn must finish with one usage receipt and one matching terminal event.");
        if (usage.TokensIn < 0 || usage.TokensOut < 0 || usage.ReportedUsd < 0)
            throw new InvalidOperationException("Missing usage must be null; reported values must be nonnegative.");
        if ((outcome == StopReason.Failed && string.IsNullOrWhiteSpace(end.ErrorCode)) ||
            (outcome == StopReason.Completed && end.ErrorCode != null))
            throw new InvalidOperationException("The terminal error code must agree with the turn outcome.");

        var permissions = new HashSet<string>(StringComparer.Ordinal);
        var started = new HashSet<string>(StringComparer.Ordinal);
        var finished = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in events)
        {
            switch (item)
            {
                case TextDelta delta when string.IsNullOrWhiteSpace(delta.MessageId):
                    throw new InvalidOperationException("Text must identify the message being streamed.");
                case PermissionRequested p when string.IsNullOrWhiteSpace(p.RequestId) || !permissions.Add(p.RequestId):
                    throw new InvalidOperationException("Each permission request must have a distinct ID.");
                case ToolCallStarted call when string.IsNullOrWhiteSpace(call.ToolCallId) || !started.Add(call.ToolCallId):
                    throw new InvalidOperationException("Each tool invocation must have a distinct ID.");
                case ToolCallCompleted done when !started.Contains(done.ToolCallId) || !finished.Add(done.ToolCallId):
                    throw new InvalidOperationException("A tool completion must close an open invocation.");
            }
        }
        if (outcome == StopReason.Completed && started.Count != finished.Count)
            throw new InvalidOperationException("A completed turn cannot leave tools running.");
    }
}
