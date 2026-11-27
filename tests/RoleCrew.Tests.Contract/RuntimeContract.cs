using RoleCrew.Runtimes;

internal static class RuntimeContract
{
    internal static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    private static async Task<List<RuntimeEvent>> Collect(IAsyncEnumerable<RuntimeEvent> stream)
    {
        var result = new List<RuntimeEvent>();
        await foreach (var item in stream) result.Add(item);
        return result;
    }

    // Each adapter supplies recorded agents with these scenario names.
    internal static async Task Verify(IAgentRuntime runtime)
    {
        Check((await runtime.ProbeAsync(default)).Available, "adapter is available");
        await using (var analyst = await runtime.StartSessionAsync(new("analyst"), default))
        {
            await using var stream = analyst.SendAsync(new("first", "Review"), default).GetAsyncEnumerator();
            var events = new List<RuntimeEvent>();
            while (await stream.MoveNextAsync())
            {
                events.Add(stream.Current);
                if (stream.Current is not PermissionRequested permission) continue;
                Check(permission.Kind == PermissionKind.Write && permission.Paths.Single() == "reports/sales.md", "permission carries scope");
                var nextEvent = stream.MoveNextAsync().AsTask();
                Check(!nextEvent.IsCompleted, "no tool call before owner response");
                await MustReject(() => analyst.RespondAsync("wrong", ApprovalDecision.Approve, default));
                await analyst.RespondAsync(permission.RequestId, ApprovalDecision.Approve, default);
                Check(await nextEvent.WaitAsync(TimeSpan.FromSeconds(2)), "approval releases the pending step");
                events.Add(stream.Current);
                await MustReject(() => analyst.RespondAsync(permission.RequestId, ApprovalDecision.Approve, default));
            }
            TurnContract.Verify(events, StopReason.Completed);
            Check(events is [TextDelta a, TextDelta b, PermissionRequested, ToolCallStarted started,
                ToolCallCompleted finished, Usage { TokensIn: 8, TokensOut: 3, ReportedUsd: 0 },
                TurnEnded { Reason: StopReason.Completed, ErrorCode: null }] &&
                a.Text + b.Text == "Profit €42" && a.MessageId == b.MessageId && started.ToolCallId == finished.ToolCallId &&
                started.Args.GetProperty("amount").GetInt32() == 42 && finished.Result!.Value.GetProperty("saved").GetBoolean(),
                "stream order, text identity, tool correlation, usage and one terminal event");
            var next = await Collect(analyst.SendAsync(new("second", "Continue"), default));
            TurnContract.Verify(next, StopReason.Completed);
            Check(next is [TextDelta { Text: "Finished" }, Usage { ReportedUsd: null, TokensIn: null, TokensOut: null },
                TurnEnded { Reason: StopReason.Completed }], "next turn has its own script and explicitly unknown usage");
        }
        await using (var denied = await runtime.StartSessionAsync(new("analyst"), default))
        {
            var seen = new List<RuntimeEvent>();
            await foreach (var item in denied.SendAsync(new("deny", "Review"), default))
            {
                seen.Add(item);
                if (item is PermissionRequested p) await denied.RespondAsync(p.RequestId, ApprovalDecision.Reject, default);
            }
            TurnContract.Verify(seen, StopReason.Denied);
            Check(seen[^1] is TurnEnded { Reason: StopReason.Denied } && !seen.OfType<ToolCallStarted>().Any(),
                "denying permission ends the turn before the tool");
        }
        foreach (var (agent, code) in new[] { ("timeout","provider.unreachable"), ("limited","provider.rate_limited"), ("bad-tool","runtime.protocol") })
        {
            await using var session = await runtime.StartSessionAsync(new(agent), default);
            var events = await Collect(session.SendAsync(new("failure", "Run"), default));
            TurnContract.Verify(events, StopReason.Failed);
            Check(events is [Usage { ReportedUsd: null }, TurnEnded { Reason: StopReason.Failed } end] && end.ErrorCode == code,
                agent + " produces one typed failure and unknown usage");
        }
        await using var delayed = await runtime.StartSessionAsync(new("delayed"), default);
        var task = Collect(delayed.SendAsync(new("cancel", "Wait"), default));
        await delayed.CancelAsync(default);
        var cancelled = await task.WaitAsync(TimeSpan.FromSeconds(2));
        TurnContract.Verify(cancelled, StopReason.Cancelled);
        Check(cancelled is [Usage, TurnEnded { Reason: StopReason.Cancelled }], "cancel wakes an in-flight turn and ends it once");

        await using var waiting = await runtime.StartSessionAsync(new("analyst"), default);
        using var cancellation = new CancellationTokenSource();
        await using var pending = waiting.SendAsync(new("permission", "Review"), default).GetAsyncEnumerator(cancellation.Token);
        while (await pending.MoveNextAsync() && pending.Current is not PermissionRequested) { }
        var request = (PermissionRequested)pending.Current;
        await MustReject(() => Collect(waiting.SendAsync(new("overlap", "Continue"), default)));
        var blocked = pending.MoveNextAsync().AsTask();
        cancellation.Cancel();
        Check(await blocked.WaitAsync(TimeSpan.FromSeconds(2)) && pending.Current is Usage &&
              await pending.MoveNextAsync() && pending.Current is TurnEnded { Reason: StopReason.Cancelled } &&
              !await pending.MoveNextAsync(), "caller cancellation releases a permission wait and fences overlapping turns");
        await MustReject(() => waiting.RespondAsync(request.RequestId, ApprovalDecision.Approve, default));
    }

    internal static async Task MustReject(Func<Task> action)
    {
        try { await action(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("Expected operation to be rejected");
    }
}
