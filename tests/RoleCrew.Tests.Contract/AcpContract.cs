using RoleCrew.Runtimes;
using RoleCrew.Runtimes.Acp;

internal static class AcpContract
{
    internal static async Task Verify()
    {
        var cwd = Path.GetFullPath(AppContext.BaseDirectory);
        foreach (var provider in new[] { "gemini", "claude" })
        {
            var packageDirectory = Path.Combine(Path.GetTempPath(), "rolecrew-acp-pin-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(packageDirectory);
            var manifest = Path.Combine(packageDirectory, "package.json");
            try
            {
                var name = provider == "gemini" ? "@google/gemini-cli" : "@agentclientprotocol/claude-agent-acp";
                var version = provider == "gemini" ? "0.71.1" : "0.93.0";
                File.WriteAllText(manifest, System.Text.Json.JsonSerializer.Serialize(new { name, version }));
                var pinned = AcpLaunch.FromPackage("node", packageDirectory, cwd, provider == "gemini");
                RuntimeContract.Check(pinned.WorkingDirectory == cwd && pinned.Arguments[0].StartsWith(packageDirectory) && !pinned.Arguments.Any(x => x.Contains("bypass")), "ACP pinned package launch");
                File.WriteAllText(manifest, System.Text.Json.JsonSerializer.Serialize(new { name, version = "999" }));
                await RuntimeContract.MustReject(() => Task.FromResult(AcpLaunch.FromPackage("node", packageDirectory, cwd, provider == "gemini")));
            }
            finally { File.Delete(manifest); Directory.Delete(packageDirectory); }
            var runtime = new AcpRuntime(new("node", [Path.Combine(cwd, "fixtures", "acp-agent.cjs"), provider], cwd));
            RuntimeContract.Check((await runtime.ProbeAsync(default)).Available, "ACP initialization probe");
            foreach (var (acpKind, expected) in new (string?, PermissionKind)[] {
                ("edit", PermissionKind.Write), ("delete", PermissionKind.Write), ("move", PermissionKind.Write),
                ("execute", PermissionKind.Command), ("fetch", PermissionKind.Command), ("switch_mode", PermissionKind.Command),
                ("other", PermissionKind.Command), (null, PermissionKind.Command), ("future-kind", PermissionKind.Command),
                ("read", PermissionKind.EveryStep), ("search", PermissionKind.EveryStep), ("think", PermissionKind.EveryStep) })
                RuntimeContract.Check(AcpRuntime.PermissionKindFor(acpKind) == expected, "ACP kind mapping " + (acpKind ?? "null"));
            // The crew's MCP server reaches the agent in session/new (the fixture exits when its shape is wrong).
            var crewMcp = new McpServerSpec("rolecrew-crew", "rolecrew-core", ["--crew-mcp"], new Dictionary<string, string> { ["ROLECREW_MCP_PIPE"] = "pipe", ["ROLECREW_MCP_TOKEN"] = "token" });
            using var crewDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await using (var crewSession = await runtime.StartSessionAsync(new("agent") { Mcp = crewMcp }, crewDeadline.Token))
            {
                var crewEvents = new List<RuntimeEvent>();
                await foreach (var item in crewSession.SendAsync(new("turn", "crew"), crewDeadline.Token))
                {
                    crewEvents.Add(item);
                    if (item is PermissionRequested permission)
                    {
                        RuntimeContract.Check(permission.Kind == PermissionKind.Write && permission.Paths.SequenceEqual(["report.md"]), "ACP crew permission scope");
                        await crewSession.RespondAsync(permission.RequestId, ApprovalDecision.Approve, crewDeadline.Token);
                    }
                }
                RuntimeContract.Check(crewEvents.OfType<PermissionRequested>().Count() == 1, "ACP crew turn requested one approval");
                TurnContract.Verify(crewEvents, StopReason.Completed);
            }
            foreach (var mode in new[] { "minimal-permission", "partial", "normal", "deny", "cancel", "error", "malformed", "unsafe", "exit", "wrong-session", "orphan" })
            {
                if (mode == "orphan" && !OperatingSystem.IsWindows()) continue;
                await using var session = await runtime.StartSessionAsync(new("agent"), default);
                var events = new List<RuntimeEvent>();
                await foreach (var item in session.SendAsync(new("turn", mode), default))
                {
                    events.Add(item);
                    if (item is PermissionRequested permission)
                    {
                        if (mode == "minimal-permission") RuntimeContract.Check(permission.Detail == "Agent operation" && permission.Paths.Count == 0 && permission.Kind == PermissionKind.Command, "ACP partial permission has a safe descriptive fallback");
                        if (mode == "partial") RuntimeContract.Check(permission.Detail == "Write final report" && permission.Paths.SequenceEqual(new[] { "final.md" }) && permission.Kind == PermissionKind.Write, "ACP permission inherits accumulated metadata and ignores null patches");
                        await RuntimeContract.MustReject(() => session.RespondAsync("unknown", ApprovalDecision.Approve, default));
                        if (mode == "cancel") await session.CancelAsync(default);
                        else await session.RespondAsync(permission.RequestId, mode == "deny" ? ApprovalDecision.Reject : ApprovalDecision.Approve, default);
                        await RuntimeContract.MustReject(() => session.RespondAsync(permission.RequestId, ApprovalDecision.Approve, default));
                    }
                }
                var reason = mode switch { "normal" or "partial" or "minimal-permission" => StopReason.Completed, "deny" or "unsafe" => StopReason.Denied, "cancel" => StopReason.Cancelled, _ => StopReason.Failed };
                TurnContract.Verify(events, reason);
                RuntimeContract.Check(events.Count(x => x is TurnEnded) == 1 && events[^1] is TurnEnded end && end.Reason == reason && events[^2] is Usage { ReportedUsd: null }, "ACP terminal " + mode);
                if (mode == "partial")
                {
                    var tool = events.OfType<ToolCallStarted>().Single();
                    var done = events.OfType<ToolCallCompleted>().Single();
                    RuntimeContract.Check(tool.Name == "Write final report" && tool.Args.GetProperty("amount").GetInt32() == 42 && tool.Args.GetProperty("path").GetString() == "final.md", "ACP split title and input survive status-only updates");
                    RuntimeContract.Check(done.ToolCallId == tool.ToolCallId && done.Ok && done.Result!.Value.GetProperty("saved").GetBoolean(), "ACP split output survives null and completion-only updates");
                }
                if (mode == "normal")
                {
                    RuntimeContract.Check(events.OfType<TextDelta>().Select(x => x.Text).SequenceEqual(new[] { "Hello ", "world" }), "ACP text chunks");
                    RuntimeContract.Check(events.OfType<ToolCallStarted>().Single().ToolCallId == events.OfType<ToolCallCompleted>().Single().ToolCallId, "ACP tools correlate");
                    var again = new List<RuntimeEvent>();
                    await foreach (var next in session.SendAsync(new("next", "normal"), default))
                    {
                        again.Add(next);
                        if (next is PermissionRequested p) await session.RespondAsync(p.RequestId, ApprovalDecision.Approve, default);
                    }
                    TurnContract.Verify(again, StopReason.Completed);
                }
                if (mode == "exit") RuntimeContract.Check(events.OfType<TextDelta>().Single().Text == "partial", "ACP preserves partial output on crash");
                if (mode == "orphan" && OperatingSystem.IsWindows())
                {
                    var pid = int.Parse(events.OfType<TextDelta>().Single().Text);
                    try
                    {
                        using var child = System.Diagnostics.Process.GetProcessById(pid);
                        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    }
                    catch (ArgumentException) { }
                    RuntimeContract.Check(true, "ACP job contains orphaned descendant");
                }
            }
            await using var waiting = await runtime.StartSessionAsync(new("agent"), default);
            using var cancel = new CancellationTokenSource();
            await using var enumerator = waiting.SendAsync(new("caller", "normal"), cancel.Token).GetAsyncEnumerator();
            RuntimeContract.Check(await enumerator.MoveNextAsync() && enumerator.Current is PermissionRequested, "ACP awaits explicit owner response");
            await RuntimeContract.MustReject(async () => { await foreach (var _ in waiting.SendAsync(new("overlap", "normal"), default)) { } });
            var pending = enumerator.MoveNextAsync().AsTask();
            RuntimeContract.Check(!pending.IsCompleted, "ACP permission wait does not grant implicitly");
            cancel.Cancel();
            var cancelled = new List<RuntimeEvent>();
            if (await pending.WaitAsync(TimeSpan.FromSeconds(5))) cancelled.Add(enumerator.Current);
            while (await enumerator.MoveNextAsync()) cancelled.Add(enumerator.Current);
            TurnContract.Verify(cancelled, StopReason.Cancelled);
        }
    }
}
