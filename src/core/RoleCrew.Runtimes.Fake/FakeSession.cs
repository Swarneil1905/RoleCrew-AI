using System.Runtime.CompilerServices;

namespace RoleCrew.Runtimes.Fake;

internal sealed class FakeSession(IReadOnlyList<List<Step>> turns, TimeProvider clock, Func<string> nextId) : IAgentSession
{
    private readonly object gate = new();
    private int cursor;
    private bool disposed;
    private CancellationTokenSource? active;
    private PendingApproval? pending;
    private sealed record PendingApproval(string Id, TaskCompletionSource<ApprovalDecision> Answer);

    public async IAsyncEnumerable<RuntimeEvent> SendAsync(TurnInput input,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input.TurnId);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        IReadOnlyList<Step> steps;
        bool exhausted;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (active != null) throw new InvalidOperationException("A turn is already running.");
            active = lifetime;
            exhausted = cursor == turns.Count;
            steps = exhausted || ct.IsCancellationRequested ? [] : turns[cursor++];
        }
        var token = lifetime.Token;
        var end = exhausted ? new TurnEnded(StopReason.Failed, "runtime.protocol") : new TurnEnded(StopReason.Completed);
        var reportedUsage = false;
        string? messageId = null;
        var proposals = new Dictionary<string, string>();
        try
        {
            foreach (var step in steps)
            {
                if (token.IsCancellationRequested || end.Reason != StopReason.Completed) break;
                if (step.Text != null)
                {
                    messageId ??= nextId();
                    yield return new TextDelta(messageId, step.Text);
                    continue;
                }
                if (step.DelayMs is int ms)
                {
                    try { await Task.Delay(TimeSpan.FromMilliseconds(ms), clock, token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                    continue;
                }

                messageId = null;
                if (step.Patch is { } patch)
                {
                    var proposal = nextId();
                    if (patch.Id != null) proposals[patch.Id] = proposal;
                    yield return new FilePatch(patch.Path!, patch.Added, patch.Removed, patch.State) { ProposalId = proposal, Patch = patch.Unified };
                }
                else if (step.Permission is { } permission)
                {
                    var request = new PendingApproval(nextId(), new(TaskCreationOptions.RunContinuationsAsynchronously));
                    lock (gate) pending = request;
                    yield return new PermissionRequested(request.Id, permission.Kind!.Value, permission.Detail!,
                        Array.AsReadOnly(permission.Paths ?? []))
                        { ProposalId = permission.Proposal is { } cited ? proposals.GetValueOrDefault(cited) : null };
                    try
                    {
                        if (await request.Answer.Task.WaitAsync(token).ConfigureAwait(false) == ApprovalDecision.Reject)
                            end = new TurnEnded(StopReason.Denied);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                }
                else if (step.Tool is { } tool)
                {
                    if (!tool.Valid) { end = new TurnEnded(StopReason.Failed, "runtime.protocol"); continue; }
                    var id = nextId();
                    yield return new ToolCallStarted(id, tool.Name!, tool.Arguments);
                    if (!token.IsCancellationRequested) yield return new ToolCallCompleted(id, tool.Ok, tool.Response);
                }
                else if (step.Usage is { } usage)
                {
                    reportedUsage = true;
                    yield return new Usage(usage.TokensIn, usage.TokensOut, usage.Usd, usage.Model);
                }
                else
                {
                    var code = step.Error switch {
                        "429" => "provider.rate_limited", "timeout" => "provider.unreachable",
                        "malformed_tool_call" => "runtime.protocol", _ => throw new InvalidOperationException("Invalid step.")
                    };
                    end = new TurnEnded(StopReason.Failed, code);
                }
            }
            if (!reportedUsage) yield return new Usage(null, null, null, null);
            yield return token.IsCancellationRequested ? new TurnEnded(StopReason.Cancelled) : end;
        }
        finally
        {
            lock (gate) { pending = null; active = null; }
        }
    }

    public Task RespondAsync(string requestId, ApprovalDecision decision, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(decision)) throw new ArgumentOutOfRangeException(nameof(decision));
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (pending == null || pending.Id != requestId || active?.IsCancellationRequested != false)
                throw new InvalidOperationException("No matching open permission request.");
            pending.Answer.SetResult(decision);
            pending = null;
        }
        return Task.CompletedTask;
    }

    public Task CancelAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (gate) active?.Cancel();
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        lock (gate)
        {
            disposed = true;
            active?.Cancel();
        }
        return ValueTask.CompletedTask;
    }
}
