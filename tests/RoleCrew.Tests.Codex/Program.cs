using System.Text.Json;
using RoleCrew.Runtimes;
using RoleCrew.Runtimes.Codex;

if (args.Contains("--peer")) { await Peer(args.Contains("--check-local-config")); return; }
if (args.Length == 2 && args[0] == "--live")
{
    var live = new CodexRuntime(new(args[1], Environment.CurrentDirectory));
    var probe = await live.ProbeAsync(default);
    Check(probe.Available, "real initialization");
    await using var liveSession = await live.StartSessionAsync(new("probe"), default);
    Console.WriteLine("PASS real initialize + initialized + read-only thread/start: " + probe.Version);
    return;
}
var options = new CodexRuntimeOptions("dotnet", Environment.CurrentDirectory,
    [typeof(Program).Assembly.Location, "--peer"]);
var runtime = new CodexRuntime(options);
var localOptions = options with {
    LocalModel = "crew-fixture", IsolatedHome = Path.GetTempPath(),
    ArgumentPrefix = [typeof(Program).Assembly.Location, "--peer", "--check-local-config"]
};
var fixtureMcp = new McpServerSpec("rolecrew-crew", "RoleCrew.Core.exe", ["--crew-mcp"],
    new Dictionary<string, string> { ["ROLECREW_MCP_PIPE"] = "fixture-pipe", ["ROLECREW_MCP_TOKEN"] = "fixture-token" });
await using (var configured = await new CodexRuntime(localOptions).StartSessionAsync(new("lead") { Mcp = fixtureMcp }, default))
    Console.WriteLine("PASS local Codex adapter sends the selected model, read-only settings, and scoped MCP launch");
Check((await runtime.ProbeAsync(default)).Version!.Contains("0.171.0-alpha.13.2"), "captured initialize reply");
foreach (var deny in new[] { false, true })
{
    await using var session = await runtime.StartSessionAsync(new("agent"), default);
    var events = new List<RuntimeEvent>();
    await foreach (var e in session.SendAsync(new("turn", "hello"), default))
    {
        events.Add(e);
        if (e is PermissionRequested p)
        {
            Check(p.ProposalId == null, "command approval cites no patch");
            await Reject(() => session.RespondAsync("unknown", ApprovalDecision.Approve, default));
            await session.RespondAsync(p.RequestId, deny ? ApprovalDecision.Reject : ApprovalDecision.Approve, default);
            await Reject(() => session.RespondAsync(p.RequestId, ApprovalDecision.Approve, default));
        }
    }
    Check(events.OfType<ToolCallCompleted>().Single().TerminalText == (deny ? null : "hello from command"), "command output");
    Check(events.OfType<TextDelta>().Single().Text == "hello €", "text");
    Check(events.OfType<TurnEnded>().Single().Reason == (deny ? StopReason.Denied : StopReason.Completed), "terminal");
    Check(events.OfType<Usage>().Single().ReportedUsd is null, "unknown cost");
    TurnContract.Verify(events, deny ? StopReason.Denied : StopReason.Completed);
}
await using (var session = await runtime.StartSessionAsync(new("agent"), default))
{
    foreach (var (scenario, expectedIn, expectedOut) in new (string, int?, int?)[]
        { ("usage", 25, 7), ("usage", 25, 7), ("usage-missing", null, null), ("usage", null, null),
          ("usage", 25, 7), ("usage-partial", 25, null), ("usage", 25, null), ("usage", 25, 7) })
    {
        var events = new List<RuntimeEvent>();
        await foreach (var e in session.SendAsync(new("usage-turn", scenario), default)) events.Add(e);
        TurnContract.Verify(events, StopReason.Completed);
        var usage = events.OfType<Usage>().Single();
        Check(usage.TokensIn == expectedIn && usage.TokensOut == expectedOut, "cumulative usage delta across tool loops and turns");
    }
}
await using (var session = await runtime.StartSessionAsync(new("agent"), default))
{
    await using var stream = session.SendAsync(new("cancel", "wait"), default).GetAsyncEnumerator();
    var rest = new List<RuntimeEvent>();
    while (await stream.MoveNextAsync()) { rest.Add(stream.Current); if (stream.Current is PermissionRequested) break; }
    Check(rest.Last() is PermissionRequested, "permission arrives");
    await Reject(async () => { await foreach (var e in session.SendAsync(new("overlap", "hello"), default)) { } });
    await session.CancelAsync(default);
    while (await stream.MoveNextAsync()) rest.Add(stream.Current);
    Check(rest.OfType<TurnEnded>().Single().Reason == StopReason.Cancelled, "cancel");
    TurnContract.Verify(rest, StopReason.Cancelled);
}
await using (var session = await runtime.StartSessionAsync(new("agent"), default))
{
    for (var i = 0; i < 2; i++)
    {
        var events = new List<RuntimeEvent>();
        await foreach (var e in session.SendAsync(new("file-" + i, "file"), default))
        {
            events.Add(e);
            if (e is PermissionRequested p)
            {
                Check(p.Kind == PermissionKind.Write && p.Paths.SequenceEqual(new[] { "reports/result.txt" }), "file scope");
                var proposal = events.OfType<FilePatch>().Single();
                Check(proposal.State == "proposed" && proposal.Patch == "@@ -0,0 +1,1 @@\n+result" && proposal.Added == 1, "proposed patch before permission");
                Check(p.ProposalId == proposal.ProposalId && p.ProposalId == "command", "file approval cites its fileChange item");
                await session.RespondAsync(p.RequestId, ApprovalDecision.Approve, default);
            }
        }
        TurnContract.Verify(events, StopReason.Completed);
        Check(events.OfType<FileChanged>().Single().Patch == events.OfType<FilePatch>().First().Patch, "applied patch retains proposed contents");
    }
}
await using (var session = await runtime.StartSessionAsync(new("agent"), default))
{
    using var cancellation = new CancellationTokenSource();
    var events = new List<RuntimeEvent>();
    await foreach (var e in session.SendAsync(new("token", "hello"), cancellation.Token))
    {
        events.Add(e);
        if (e is PermissionRequested) cancellation.Cancel();
    }
    TurnContract.Verify(events, StopReason.Cancelled);
}
foreach (var scenario in new[] { "malformed", "crash", "limited", "unsupported" })
{
    await using var session = await runtime.StartSessionAsync(new("agent"), default);
    var events = new List<RuntimeEvent>();
    await foreach (var e in session.SendAsync(new("failure", scenario), default)) events.Add(e);
    TurnContract.Verify(events, StopReason.Failed);
    Check(events.OfType<TurnEnded>().Single().ErrorCode == (scenario == "limited" ? "provider.rate_limited" : scenario is "malformed" or "unsupported" ? "runtime.protocol" : "provider.unreachable"), scenario);
}
await using (var session = await runtime.StartSessionAsync(new("agent"), default))
{
    await using var stream = session.SendAsync(new("dispose", "pid"), default).GetAsyncEnumerator();
    Check(await stream.MoveNextAsync() && stream.Current is TextDelta, "child identifies itself");
    using var child = System.Diagnostics.Process.GetProcessById(int.Parse(((TextDelta)stream.Current).Text));
    await session.DisposeAsync();
    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
    Check(child.HasExited, "disposal reaps the supervised child");
}
Console.WriteLine("PASS Codex protocol subprocess tests");
static void Check(bool value, string label) { if (!value) throw new Exception(label); }
static async Task Reject(Func<Task> action) { try { await action(); } catch (InvalidOperationException) { return; } throw new Exception("Expected rejection"); }
static async Task Peer(bool checkLocalConfig)
{
    object? approval = null;
    string scenario = "";
    var totalIn = 0;
    var totalOut = 0;
    while (await Console.In.ReadLineAsync() is { } line)
    {
        var m = JsonDocument.Parse(line).RootElement;
        if (!m.TryGetProperty("method", out var method))
        {
            Check(m.GetProperty("id").GetInt32() == 700, "approval correlation");
            var decision = m.GetProperty("result").GetProperty("decision").GetString();
            Check(decision is "accept" or "decline", "one-time approval only");
            await Emit(new { method = "item/completed", @params = new { threadId = "thread", turnId = "turn", item = new { type = scenario == "file" ? "fileChange" : "commandExecution", id = "command", status = decision == "accept" ? "completed" : "declined", aggregatedOutput = decision == "accept" ? "hello from command" : null, exitCode = decision == "accept" ? 0 : (int?)null } } });
            totalIn += 9; totalOut += 4;
            await Emit(new { method = "thread/tokenUsage/updated", @params = new { threadId = "thread", turnId = "turn", tokenUsage = new { last = new { inputTokens = 9, outputTokens = 4 }, total = new { inputTokens = totalIn, outputTokens = totalOut } } } });
            await Emit(new { method = "turn/completed", @params = new { threadId = "thread", turn = new { id = "turn", status = "completed" } } });
            continue;
        }
        var id = m.TryGetProperty("id", out var ident) ? ident.Clone() : default;
        switch (method.GetString())
        {
            case "initialize":
                var captured = JsonDocument.Parse(File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "fixtures", "initialize.ndjson"))[1]);
                await Emit(new { id, result = captured.RootElement.GetProperty("result") }); break;
            case "thread/start":
                var p = m.GetProperty("params");
                Check(p.GetProperty("sandbox").GetString() == "read-only", "read-only default");
                Check(p.GetProperty("approvalsReviewer").GetString() == "user", "human approval");
                if (checkLocalConfig)
                {
                    Check(p.GetProperty("model").GetString() == "crew-fixture" && p.GetProperty("modelProvider").GetString() == "rolecrew-local", "local model selection");
                    var config = p.GetProperty("config");
                    var provider = config.GetProperty("model_providers").GetProperty("rolecrew-local");
                    Check(provider.GetProperty("base_url").GetString() == "http://localhost:11434/v1" &&
                        !provider.GetProperty("requires_openai_auth").GetBoolean(), "local provider endpoint");
                    var mcp = config.GetProperty("mcp_servers").GetProperty("rolecrew-crew");
                    Check(mcp.GetProperty("command").GetString() == "RoleCrew.Core.exe" &&
                        mcp.GetProperty("args").EnumerateArray().Select(a => a.GetString()).SequenceEqual(["--crew-mcp"]), "MCP relay command");
                    var env = mcp.GetProperty("env");
                    Check(env.GetProperty("ROLECREW_MCP_PIPE").GetString() == "fixture-pipe" &&
                        env.GetProperty("ROLECREW_MCP_TOKEN").GetString() == "fixture-token", "turn credentials routed to the relay");
                }
                await Emit(new { id, result = new { thread = new { id = "thread" } } }); break;
            case "turn/start":
                scenario = m.GetProperty("params").GetProperty("input")[0].GetProperty("text").GetString()!;
                await Emit(new { id, result = new { turn = new { id = "turn" } } });
                if (scenario.StartsWith("usage"))
                {
                    foreach (var (input, output) in new[] { (10, 3), (15, 4) })
                    {
                        totalIn += input; totalOut += output;
                        if (scenario != "usage-missing")
                            await Emit(new { method = "thread/tokenUsage/updated", @params = new { threadId = "thread", turnId = "turn", tokenUsage = new { last = new { inputTokens = input, outputTokens = output }, total = new { inputTokens = totalIn, outputTokens = scenario == "usage-partial" ? (int?)null : totalOut } } } });
                    }
                    await Emit(new { method = "turn/completed", @params = new { threadId = "thread", turn = new { id = "turn", status = "completed" } } });
                    continue;
                }
                if (scenario == "crash") return;
                if (scenario == "malformed") { await Console.Out.WriteLineAsync("not json"); await Console.Out.FlushAsync(); continue; }
                if (scenario == "limited") { await Emit(new { method = "turn/completed", @params = new { threadId = "thread", turn = new { id = "turn", status = "failed", error = new { codexErrorInfo = "rateLimitExceeded" } } } }); continue; }
                if (scenario == "unsupported") { await Emit(new { id = 700, method = "unsupported/request", @params = new { threadId = "thread", turnId = "turn" } }); continue; }
                await Emit(new { method = "item/agentMessage/delta", @params = new { threadId = "thread", turnId = "turn", itemId = "message", delta = scenario == "pid" ? Environment.ProcessId.ToString() : "hello €" } });
                await Emit(new { method = "item/started", @params = new { threadId = "thread", turnId = "turn", item = new { type = scenario == "file" ? "fileChange" : "commandExecution", id = "command", command = "echo hello", status = "inProgress", changes = new[] { new { path = "reports/result.txt", kind = new { type = "add" }, diff = "result\n" } } } } });
                approval = new { id = 700, method = scenario == "file" ? "item/fileChange/requestApproval" : "item/commandExecution/requestApproval", @params = new { threadId = "thread", turnId = "turn", itemId = "command", command = "echo hello", cwd = Environment.CurrentDirectory } };
                await Emit(approval); break;
            case "turn/interrupt": await Emit(new { id, result = new { } }); break;
        }
    }
}
static async Task Emit(object value) { await Console.Out.WriteLineAsync(JsonSerializer.Serialize(value)); await Console.Out.FlushAsync(); }
