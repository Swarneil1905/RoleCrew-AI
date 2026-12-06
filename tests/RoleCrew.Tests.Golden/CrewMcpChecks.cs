using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RoleCrew.CrewMcp;
using RoleCrew.Domain;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Runtimes;
using RoleCrew.Runtimes.Fake;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

// Crew MCP tools: scope, wire events, ledger, owner questions, delegation, in-process model tools and the pipe.
internal static partial class Program
{
    private static string McpCall(string tool, object args, int id = 1) => JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method = "tools/call",
        @params = new { name = tool, arguments = args } });
    private static bool McpFailed(JsonElement r) => r.TryGetProperty("error", out _) || r.GetProperty("result").GetProperty("isError").GetBoolean();
    private static string McpText(JsonElement r) => r.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
    private static async Task<JsonElement> McpSend(CrewMcpServer server, string token, string line) =>
        JsonDocument.Parse((await server.HandleAsync(token, line, default))!).RootElement.Clone();

    private static async Task CrewMcpChecks()
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-mcp-");
        try
        {
            string Sub(string name) => Directory.CreateDirectory(Path.Combine(folder.FullName, name)).FullName;
            await CrewScopeAndLedgerChecks(Sub("scope"));
            await CrewOwnerQuestionChecks(Sub("ask"));
            await CrewHttpToolChecks(Sub("http"));
            await CrewCliLaunchChecks();
            await CrewModelRuntimeChecks();
            await CrewCloudRuntimeChecks();
            await CrewTransportChecks();
            Console.WriteLine("PASS crew MCP tools are bound to their run, write wire events, route the ledger, ask the owner durably, delegate once and reject other runs");
        }
        finally { try { folder.Delete(true); } catch (IOException) { } }
    }

    private static async Task CrewCliLaunchChecks()
    {
        var (folder, host, engine) = await LaunchFixture("turns: [[{text: Ready}]]");
        try
        {
            try
            {
                await host.RunsStartAsync(new() { CrewId = "codex-local:auto", CrewFile = "watch-only", WorkspaceId = "repo",
                    Goal = "Review the sales worksheet", Budget = new() { MaxTokens = 10000, MaxUsd = "0" } }, default);
                throw new Exception("Workbench accepted a CLI lead without a per-request budget gateway.");
            }
            catch (ArgumentException e) when (e.Message.Contains("budget", StringComparison.OrdinalIgnoreCase)) { }
            Expect(engine.List().Count == 0, "A refused CLI launch left a run or approval behind.");
        }
        finally { engine.Dispose(); Directory.Delete(folder, true); }
    }

    private static RunService OpenCrew(string folder, string lead, Func<ModelSelection, IAgentRuntime>? factory = null) =>
        new(Directory.CreateDirectory(folder).FullName, factory ?? (_ => new FakeRuntime(new Dictionary<string, string> { ["assistant"] = lead,
            ["analyst"] = "turns: [[{text: \"D8 is a refund.\"}]]" }, TimeProvider.System, () => Guid.NewGuid().ToString("N")))) ;

    private static string StartFixtureCrew(RunService engine, string folder, string goal, AutonomyLevel level)
    {
        var library = new AgentLibrary(folder, folder);
        foreach (var id in new[] { "assistant", "analyst" })
            library.Save(id, $"---\nname: {id}\ndescription: {id} role\nmodel: {(id == "assistant" ? "crew" : "analyst")}\n---\n", default);
        var crews = new CrewLibrary(folder, folder);
        var autonomy = level == AutonomyLevel.ApproveEverything ? "approve-everything" : "approve-key-steps";
        crews.Save("review", $"name: review\nmode: delegation\nautonomy: {autonomy}\nmain: {{ agent: assistant, access: write }}\nsubagents: [{{ agent: analyst }}]\n", default);
        return engine.Start("ollama:crew", "repo", goal, 200000, 0, crews, "review").RunId;
    }

    private static async Task<(string Run, string Token)> LiveCrewRun(RunService engine, string folder, string goal, AutonomyLevel level = AutonomyLevel.ApproveKeySteps)
    {
        var run = StartFixtureCrew(engine, folder, goal, level);
        var preview = engine.Preview(run);
        engine.Approve(preview.PreviewId, preview.ConsentScope);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (engine.CrewToken(run) == null) await Task.Delay(10, limit.Token);
        return (run, engine.CrewToken(run)!);
    }

    private static async Task CrewScopeAndLedgerChecks(string folder)
    {
        using var engine = OpenCrew(folder, "turns: [[{text: working}, {delayMs: 30000}, {text: done}]]");
        var store = new SqliteEventStore(Path.Combine(folder, "events.db"));
        var a = await LiveCrewRun(engine, folder, "first");
        var b = await LiveCrewRun(engine, folder, "second", AutonomyLevel.ApproveEverything);
        Expect(a.Token != b.Token, "Two runs share a crew token.");
        Task<JsonElement> Send(string token, string tool, object args) => McpSend(engine.Crew, token, McpCall(tool, args));

        var names = (await McpSend(engine.Crew, a.Token, "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}"))
            .GetProperty("result").GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Order().ToArray();
        Expect(names.SequenceEqual(["ask_human", "delegate", "post_message", "request_review", "update_ledger"]), "Wrong crew tool set.");

        // Authority: unknown token, and a valid token naming a different run, both write nothing.
        int Tooled(string run) => store.Read(run).Count(e => e.Data.Type is "message.user_posted" or "rolecrew.ledger.updated" && e.Data.Actor.Kind == "agent");
        var before = (Tooled(a.Run), Tooled(b.Run));
        Expect(McpFailed(await Send("forged", "post_message", new { text = "x" })) &&
            McpFailed(await Send(a.Token, "post_message", new { runId = b.Run, text = "x" })) &&
            McpFailed(await Send(b.Token, "update_ledger", new { runId = a.Run, section = "facts", op = "append", value = "x" })) &&
            (Tooled(a.Run), Tooled(b.Run)) == before, "A call crossed runs.");

        // post_message keeps the speaker: the journal's actor is the agent, never the owner.
        Expect(!McpFailed(await Send(a.Token, "post_message", new { to = new[] { "analyst" }, text = "hello" })), "post_message failed.");
        var posted = store.Read(a.Run).Single(e => e.Data.Type == "message.user_posted" && e.Data.Actor.Kind == "agent");
        Expect(posted.Data.Actor.Id == "assistant" && posted.Data.Payload.GetProperty("text").GetString() == "hello", "The post lost its speaker.");
        Expect(store.Snapshot(b.Run).Thread.All(m => m.Text != "hello"), "A post landed in another run.");

        // update_ledger goes through the ledger service: typed input works, bad input is a tool error and changes nothing.
        Expect(!McpFailed(await Send(a.Token, "update_ledger", new { section = "facts", op = "append", value = "fact one" })) &&
            !McpFailed(await Send(a.Token, "update_ledger", new { section = "plan", op = "set", value = "[{\"id\":\"s1\",\"text\":\"Find D8\"}]" })), "Valid ledger update failed.");
        var ledger = engine.Ledger.Read(a.Run);
        Expect(ledger.Facts.Single() == "fact one" && ledger.Plan.Single().Id == "s1", "The ledger service did not see the tool's updates.");
        // The journal names the authenticated caller, not the ledger service, and fences the write by that caller's turn.
        var fact = store.Read(a.Run).Single(e => e.Data.Type == "rolecrew.ledger.updated" && e.Data.Payload.GetProperty("section").GetString() == "facts");
        Expect(fact.Data.Actor.Kind == "agent" && fact.Data.Actor.Id == posted.Data.Actor.Id && fact.Data.CausationId != null,
            "A tool ledger write was not attributed to its caller.");
        var events = store.LastSequence(a.Run);
        foreach (var bad in new object[] {
            new { section = "nope", op = "append", value = "x" }, new { section = "plan", op = "set", value = "not json" },
            new { section = "progress", op = "set", value = "{\"stepId\":\"missing\",\"status\":\"done\"}" }, new { section = "goal", op = "append", value = "x" } })
            Expect(McpFailed(await Send(a.Token, "update_ledger", bad)), "Bad ledger input was accepted: " + JsonSerializer.Serialize(bad));
        Expect(engine.Ledger.Read(a.Run) == ledger || JsonSerializer.Serialize(engine.Ledger.Read(a.Run)) == JsonSerializer.Serialize(ledger), "A refused update changed the ledger.");
        Expect(!McpFailed(await Send(a.Token, "update_ledger", new { section = "progress", op = "set", value = "{\"stepId\":\"s1\",\"status\":\"working\"}" })) &&
            engine.Ledger.Read(a.Run).Progress.Steps.Any(x => x.Id == "s1" && x.Status == StepStatus.Working), "A typed progress update was not applied.");
        var read = JsonSerializer.Serialize(engine.Ledger.Read(a.Run));
        store.Rebuild(); // replay from the journal must give the same ledger, and stall processing must still read it
        Expect(JsonSerializer.Serialize(engine.Ledger.Read(a.Run)) == read && engine.Ledger.IsActive(a.Run), "The ledger did not survive replay.");
        Expect(engine.Ledger.RecordRound(a.Run, true) == StallAction.None, "Stall processing rejected the tool-written ledger.");

        // delegate: one owner prompt for the exact packet at ApproveEverything, with an attached artifact, `agent` as an alias.
        var hash = engine.Artifacts.Put(JsonDocument.Parse("{\"kind\":\"report\",\"summary\":\"Seeded earlier finding.\",\"findings\":[],\"trace\":{\"runId\":\"" + b.Run +
            "\",\"handoffId\":\"h0\",\"fromAgent\":\"assistant\",\"toAgent\":\"analyst\",\"workerTurnId\":\"t0\",\"fromSeq\":1,\"toSeq\":2}}").RootElement);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                store.Append(b.Run, store.LastSequence(b.Run), new EventData("seed-" + Guid.NewGuid().ToString("N"), "rolecrew.artifact.recorded", new("system", null),
                    DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(new { artifactId = "seed-artifact", kind = "report", blobHash = hash })));
                break;
            }
            catch (InvalidOperationException) when (attempt < 5) { await Task.Delay(20); }
        }
        Expect(McpFailed(await Send(b.Token, "delegate", new { agent = "analyst", task = "t", inputs = new[] { "no-such-artifact" } })), "An unknown artifact was attached.");
        Expect(McpFailed(await Send(b.Token, "delegate", new { agent = "other", task = "t" })), "A non-local worker was accepted.");
        int Requested() => store.Read(b.Run).Count(e => e.Data.Type == "rolecrew.approval.requested");
        var asked = Requested();
        var delegating = Send(b.Token, "delegate", new { agent = "analyst", task = "Explain D8.", inputs = new[] { "seed-artifact" } });
        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (engine.PendingApprovals(b.Run).Count == 0) await Task.Delay(10, wait.Token);
        var packet = engine.PendingApprovals(b.Run).Single();
        var shown = engine.PreviewJson(packet.GetProperty("approvalId").GetString()!);
        Expect(shown.GetProperty("packet").GetString()!.Contains("Seeded earlier finding.") && shown.GetProperty("packet").GetString()!.StartsWith("Explain D8.") &&
            shown.GetProperty("previewId").GetString() == packet.GetProperty("approvalId").GetString() && !delegating.IsCompleted,
            "The owner was not shown the exact packet with its attachment.");
        engine.Decide(packet.GetProperty("approvalId").GetString()!, "approve", null, shown.GetProperty("consentScope").GetString(), null);
        var delegated = await delegating.WaitAsync(TimeSpan.FromSeconds(10));
        Expect(!McpFailed(delegated) && McpText(delegated).Contains("D8 is a refund."), "Delegation did not return the worker's reply.");
        Expect(Requested() - asked == 1 && engine.PendingApprovals(b.Run).Count == 0 &&
            packet.GetProperty("kind").GetString() == "spawn",
            "Delegation asked the owner more than once (the packet consent is the spawn approval).");

        // The relaunched turn replaces the token; the old one is dead and the stopped run has none.
        var old = a.Token;
        await engine.PauseAsync(a.Run);
        Expect(engine.CrewToken(a.Run) == null && McpFailed(await Send(old, "post_message", new { text = "late" })), "The token survived its turn.");
        engine.Resume(a.Run);
        var relaunch = engine.Preview(a.Run);
        engine.Approve(relaunch.PreviewId, relaunch.ConsentScope);
        using var again = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (engine.CrewToken(a.Run) == null) await Task.Delay(10, again.Token);
        Expect(engine.CrewToken(a.Run) != old && McpFailed(await Send(old, "post_message", new { text = "late" })) &&
            !McpFailed(await Send(engine.CrewToken(a.Run)!, "post_message", new { text = "relaunched" })), "A relaunch did not get its own token.");
        await engine.StopAsync(a.Run);
        await engine.StopAsync(b.Run);
        Expect(engine.CrewToken(b.Run) == null, "Token survived a stopped run.");
    }

    // Records every turn input the lead receives, then behaves like the fake runtime.
    private sealed class InputSpy(IAgentRuntime inner, List<string> inputs) : IAgentRuntime
    {
        public RuntimeKind Kind => inner.Kind;
        public Task<RuntimeProbe> ProbeAsync(CancellationToken ct) => inner.ProbeAsync(ct);
        public async Task<IAgentSession> StartSessionAsync(SessionStart start, CancellationToken ct) => new Spy(await inner.StartSessionAsync(start, ct), inputs);
        private sealed class Spy(IAgentSession inner, List<string> inputs) : IAgentSession
        {
            public IAsyncEnumerable<RuntimeEvent> SendAsync(TurnInput input, CancellationToken ct) { lock (inputs) inputs.Add(input.Text); return inner.SendAsync(input, ct); }
            public Task RespondAsync(string requestId, ApprovalDecision decision, CancellationToken ct) => inner.RespondAsync(requestId, decision, ct);
            public Task CancelAsync(CancellationToken ct) => inner.CancelAsync(ct);
            public ValueTask DisposeAsync() => inner.DisposeAsync();
        }
    }

    private static RunService OpenSpied(string folder, string script, List<string> inputs) => OpenCrew(folder, script, _ => new InputSpy(new FakeRuntime(
        new Dictionary<string, string> { ["assistant"] = script }, TimeProvider.System, () => Guid.NewGuid().ToString("N")), inputs));

    // ask_human is journaled, so it survives a restart and a dropped shim; the answer starts the lead's next turn.
    private static async Task CrewOwnerQuestionChecks(string folder)
    {
        const string script = "turns: [[{text: working}, {delayMs: 1500}, {text: done}]]";
        string run, question;
        var inputs = new List<string>();
        using (var first = OpenSpied(folder, script, inputs))
        {
            var live = await LiveCrewRun(first, folder, "ask");
            run = live.Run;
            var sent = await McpSend(first.Crew, live.Token, McpCall("ask_human", new { question = "Ship it?" }));
            Expect(!McpFailed(sent) && first.Get(run).State == "awaiting_approval", "The question did not pause the run for the owner.");
            Expect(McpFailed(await McpSend(first.Crew, live.Token, McpCall("ask_human", new { question = "Again?" }))), "A second open question was accepted.");
            await first.WaitAsync(run).WaitAsync(TimeSpan.FromSeconds(10));
            var row = first.PendingApprovals(run).Single();
            question = row.GetProperty("approvalId").GetString()!;
            Expect(row.GetProperty("kind").GetString() == "ask_human" && row.GetProperty("detail").GetString()!.Contains("Ship it?") &&
                first.Get(run).State == "awaiting_approval", "The turn end lost or answered the question.");
        } // dispose = host restart
        using var restarted = OpenSpied(folder, script, inputs);
        var recovered = restarted.PendingApprovals(run).Single();
        Expect(recovered.GetProperty("approvalId").GetString() == question && restarted.Get(run).State == "awaiting_approval", "The question did not survive the restart.");
        restarted.Decide(question, "approve", "Yes, ship", null, null);
        var next = restarted.Preview(run);
        restarted.Decide(next.PreviewId, "approve", null, next.ConsentScope, null);
        await restarted.WaitAsync(run).WaitAsync(TimeSpan.FromSeconds(10));
        Expect(restarted.Get(run).State == "completed" && inputs.Count == 2 && inputs[1].Contains("Yes, ship"), "The answer did not reach the lead's next turn.");

        // A host shutdown after the owner answers must resume from that answer, with fresh packet consent.
        var crashFolder = Path.Combine(folder, "answered-before-restart");
        var crashInputs = new List<string>();
        string crashRun;
        using (var asking = OpenSpied(crashFolder, script, crashInputs))
        {
            var active = await LiveCrewRun(asking, crashFolder, "ask then restart");
            crashRun = active.Run;
            await McpSend(asking.Crew, active.Token, McpCall("ask_human", new { question = "Which region?" }));
            asking.Decide(asking.PendingApprovals(crashRun).Single().GetProperty("approvalId").GetString()!,
                "approve", "West only", null, null);
            await asking.PauseAsync(crashRun);
        }
        using (var replay = OpenSpied(crashFolder, script, crashInputs))
        {
            replay.Resume(crashRun);
            var continuation = replay.Preview(crashRun);
            Expect(continuation.Request.Packet.Contains("West only") && replay.Get(crashRun).State == "awaiting_approval",
                "Resume after restart dropped the owner answer or skipped new packet consent.");
            replay.Approve(continuation.PreviewId, continuation.ConsentScope);
            await replay.WaitAsync(crashRun).WaitAsync(TimeSpan.FromSeconds(10));
            Expect(replay.Get(crashRun).State == "completed" && crashInputs.Last().Contains("West only"),
                "The restarted lead did not receive the owner answer exactly once.");
        }

        // Answered while the asking turn is still running: the answer starts the next turn when this one ends.
        var quickInputs = new List<string>();
        using var quick = OpenSpied(Path.Combine(folder, "quick"), script, quickInputs);
        var live2 = await LiveCrewRun(quick, Path.Combine(folder, "quick"), "ask again");
        await McpSend(quick.Crew, live2.Token, McpCall("request_review", new { summary = "Check this", files = new[] { "a.md" } }));
        var open = quick.PendingApprovals(live2.Run).Single();
        quick.Decide(open.GetProperty("approvalId").GetString()!, "approve", "Looks fine", null, null);
        await quick.WaitAsync(live2.Run).WaitAsync(TimeSpan.FromSeconds(15));
        var quickNext = quick.Preview(live2.Run);
        quick.Decide(quickNext.PreviewId, "approve", null, quickNext.ConsentScope, null);
        await quick.WaitAsync(live2.Run).WaitAsync(TimeSpan.FromSeconds(15));
        Expect(quick.Get(live2.Run).State == "completed" && quickInputs.Count == 2 && quickInputs[1].Contains("Looks fine"), "A mid-turn answer was lost.");
    }

    // A model runtime without MCP gets the same tools in-process, scoped to the same turn.
    private sealed class ToolUsingRuntime(List<string> toolNames) : IAgentRuntime
    {
        public RuntimeKind Kind => RuntimeKind.Http;
        public Task<RuntimeProbe> ProbeAsync(CancellationToken ct) => Task.FromResult(new RuntimeProbe(true));
        public Task<IAgentSession> StartSessionAsync(SessionStart start, CancellationToken ct)
        {
            toolNames.AddRange(start.Tools?.Select(t => t.Name) ?? []);
            return Task.FromResult<IAgentSession>(new Session(start));
        }
        private sealed class Session(SessionStart start) : IAgentSession
        {
            public async IAsyncEnumerable<RuntimeEvent> SendAsync(TurnInput input, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
            {
                var args = JsonSerializer.SerializeToElement(new { section = "facts", op = "append", value = "from the model" });
                yield return new ToolCallStarted("c1", "update_ledger", args);
                var text = await start.Invoke!("update_ledger", args, ct);
                yield return new ToolCallCompleted("c1", true, JsonSerializer.SerializeToElement(text));
                var post = JsonSerializer.SerializeToElement(new { text = "Model speaking" });
                yield return new ToolCallStarted("c2", "post_message", post);
                yield return new ToolCallCompleted("c2", true, JsonSerializer.SerializeToElement(await start.Invoke("post_message", post, ct)));
                yield return new TextDelta("m1", "done");
                yield return new TurnEnded(StopReason.Completed);
            }
            public Task RespondAsync(string requestId, ApprovalDecision decision, CancellationToken ct) => Task.CompletedTask;
            public Task CancelAsync(CancellationToken ct) => Task.CompletedTask;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private static async Task CrewHttpToolChecks(string folder)
    {
        var names = new List<string>();
        using var engine = OpenCrew(folder, "", _ => new ToolUsingRuntime(names));
        var run = StartFixtureCrew(engine, folder, "use tools", AutonomyLevel.ApproveKeySteps);
        var preview = engine.Preview(run);
        engine.Approve(preview.PreviewId, preview.ConsentScope);
        await engine.WaitAsync(run).WaitAsync(TimeSpan.FromSeconds(10));
        var store = new SqliteEventStore(Path.Combine(folder, "events.db"));
        Expect(engine.Get(run).State == "completed" && names.Order().SequenceEqual(["ask_human", "delegate", "post_message", "request_review", "update_ledger"]),
            "The model was not offered the five crew tools in-process.");
        Expect(engine.Ledger.Read(run).Facts.Contains("from the model") &&
            store.Read(run).Any(e => e.Data.Type == "message.user_posted" && e.Data.Actor is { Kind: "agent", Id: "assistant" }), "In-process tool calls did not reach this run.");
    }

    private sealed class ScriptedHttp(params string[] bodies) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        private int next;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct));
            return new(System.Net.HttpStatusCode.OK) { Content = new StringContent(bodies[next++]) };
        }
    }

    // Ollama native tool calling, deterministic: no live model is called.
    private static async Task CrewModelRuntimeChecks()
    {
        var http = new ScriptedHttp(
            "{\"model\":\"m\",\"message\":{\"role\":\"assistant\",\"content\":\"\",\"tool_calls\":[{\"function\":{\"name\":\"post_message\",\"arguments\":{\"text\":\"Ship it?\"}}}]},\"done\":false}\n" +
            "{\"model\":\"m\",\"message\":{\"role\":\"assistant\",\"content\":\"\"},\"done\":true,\"prompt_eval_count\":3,\"eval_count\":2}\n",
            "{\"model\":\"m\",\"message\":{\"role\":\"assistant\",\"content\":\"Posted.\"},\"done\":true,\"prompt_eval_count\":4,\"eval_count\":1}\n");
        using var runtime = new ModelRuntime(new("ollama", "m"), _ => ValueTask.FromResult<string?>(null), http);
        var schema = JsonSerializer.SerializeToElement(new { type = "object" });
        string? invoked = null;
        await using var session = await runtime.StartSessionAsync(new("assistant") { Tools = [new("post_message", "Ask", schema)],
            Invoke = (name, args, _) => { invoked = name + args.GetProperty("text").GetString(); return Task.FromResult("Sent."); } }, default);
        var events = new List<RuntimeEvent>();
        await foreach (var item in session.SendAsync(new("t1", "go"), default)) events.Add(item);
        Expect(invoked == "post_messageShip it?" && events.OfType<ToolCallCompleted>().Single().Ok &&
            events.OfType<ToolResultsReady>().Single().NextPacket.Contains("Sent.") &&
            events.OfType<RoleCrew.Runtimes.Usage>().Single() is { TokensIn: 3, TokensOut: 2 } &&
            events[^1] is TurnEnded { Reason: StopReason.Completed }, "Tool results or usage were lost.");
        Expect(http.Requests.Count == 1 &&
            JsonNode.Parse(http.Requests[0])!["tools"]![0]!["function"]!["name"]!.GetValue<string>() == "post_message",
            "The adapter must return tool results to the engine for a new owner-approved dispatch.");
        // Without tools a tool call still fails closed.
        var bare = new ScriptedHttp("{\"model\":\"m\",\"message\":{\"content\":\"\",\"tool_calls\":[{\"function\":{\"name\":\"x\",\"arguments\":{}}}]},\"done\":true}\n");
        using var plain = new ModelRuntime(new("ollama", "m"), _ => ValueTask.FromResult<string?>(null), bare);
        await using var plainSession = await plain.StartSessionAsync(new("assistant"), default);
        var ended = new List<RuntimeEvent>();
        await foreach (var item in plainSession.SendAsync(new("t1", "go"), default)) ended.Add(item);
        Expect(ended[^1] is TurnEnded { Reason: StopReason.Failed }, "A tool call without tools was accepted.");
    }

    // An Anthropic lead calls a crew tool through its native format; the key stays out of the request body and the events.
    private static async Task CrewCloudRuntimeChecks()
    {
        var http = new ScriptedHttp(string.Join("\n\n", [
            "data: {\"type\":\"message_start\",\"message\":{\"model\":\"m\",\"usage\":{\"input_tokens\":5,\"output_tokens\":1}}}",
            "data: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"tool_use\",\"name\":\"post_message\"}}",
            "data: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"{\\\"text\\\":\\\"Ship it? sk-golden-secret\\\"}\"}}",
            "data: {\"type\":\"message_delta\",\"usage\":{\"output_tokens\":2}}", "data: {\"type\":\"message_stop\"}", ""]));
        using var runtime = new ModelRuntime(new("anthropic", "m"), _ => ValueTask.FromResult<string?>("sk-golden-secret"), http);
        string? invoked = null;
        await using var session = await runtime.StartSessionAsync(new("lead") { Tools = [new("post_message", "Ask", JsonSerializer.SerializeToElement(new { type = "object" }))],
            Invoke = (name, args, _) => { invoked = name + args.GetProperty("text").GetString(); return Task.FromResult("Sent."); } }, default);
        var events = new List<RuntimeEvent>();
        await foreach (var item in session.SendAsync(new("t1", "go"), default)) events.Add(item);
        Expect(invoked == "post_messageShip it? [REDACTED]" && events.OfType<ToolResultsReady>().Single().NextPacket.Contains("Sent.") &&
            events.OfType<RoleCrew.Runtimes.Usage>().Single() is { TokensIn: 5, TokensOut: 2 } && events[^1] is TurnEnded { Reason: StopReason.Completed },
            "The Anthropic tool call or its usage was lost.");
        Expect(JsonNode.Parse(http.Requests[0])!["tools"]![0]!["input_schema"] != null &&
            !http.Requests[0].Contains("sk-golden-secret") && !string.Join("", events).Contains("sk-golden-secret"), "The key reached a request body or an event.");
    }

    private sealed class StubHost : ICrewToolHost
    {
        public TaskCompletionSource Cancelled { get; } = new();
        public void PostMessage(CrewScope scope, string[]? to, string text) => throw new IOException("C:/secret/path " + text);
        public void UpdateLedger(CrewScope scope, string section, string op, string value) { }
        public string AskOwner(CrewScope scope, string kind, string text, string[] files) => "ok";
        public async Task<string> DelegateAsync(CrewScope scope, string agentId, string task, string[] inputs, string artifactKind, CancellationToken ct)
        {
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { Cancelled.SetResult(); throw; }
            return "";
        }
    }

    private static async Task CrewTransportChecks()
    {
        var host = new StubHost();
        var server = new CrewMcpServer(host);
        var token = server.Issue(new("run-a", "assistant", "t1", "l1"));
        var pipeName = "rolecrew-test-" + Guid.NewGuid().ToString("N");
        using var serve = new CancellationTokenSource();
        _ = CrewMcpPipe.ServeAsync(server, pipeName, serve.Token, TimeSpan.FromMilliseconds(500)).ContinueWith(_ => { });
        async Task<NamedPipeClientStream> Connect()
        {
            var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await client.ConnectAsync(5000);
            return client;
        }
        static StreamWriter Writer(Stream s) => new(s, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        async Task<string?> Once(string first, string line)
        {
            using var client = await Connect();
            using var reader = new StreamReader(client, new UTF8Encoding(false));
            var writer = Writer(client);
            try
            {
                await writer.WriteLineAsync(first);
                await writer.WriteLineAsync(line);
                return await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (IOException) { return null; } // the core hung up
        }
        Expect(await Once(token, McpCall("update_ledger", new { section = "facts", op = "append", value = "x" })) is { } ok && ok.Contains("Ledger updated"), "Pipe call failed.");
        var initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize"}""";
        Expect(await Once(token, initialize.PadRight(1024 * 1024)) is { } ready && ready.Contains("serverInfo"), "An in-limit request should be accepted.");
        Expect(await Once(token, initialize.PadRight(1024 * 1024 + 1)) == null, "Oversized MCP frame should close the connection.");
        // Start the same core entry point a CLI client launches. Keep stdin open until the reply is read.
        var relayStart = new System.Diagnostics.ProcessStartInfo("dotnet") {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
        };
        relayStart.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "RoleCrew.Core.dll"));
        relayStart.ArgumentList.Add("--crew-mcp");
        relayStart.Environment["ROLECREW_MCP_PIPE"] = pipeName;
        relayStart.Environment["ROLECREW_MCP_TOKEN"] = token;
        using (var relay = System.Diagnostics.Process.Start(relayStart)!)
        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
        {
            try
            {
                relay.StandardInput.NewLine = "\r\n";
                await relay.StandardInput.WriteLineAsync(McpCall("update_ledger", new { section = "facts", op = "append", value = "via stdio" }, 19).PadRight(1024 * 1024));
                var line = await relay.StandardOutput.ReadLineAsync(deadline.Token);
                using var reply = JsonDocument.Parse(line ?? throw new IOException("Core relay exited before replying."));
                Expect(reply.RootElement.GetProperty("id").GetInt32() == 19 && !McpFailed(reply.RootElement) &&
                    line.Contains("Ledger updated"), "The shipped stdio relay did not return the crew tool response.");
                relay.StandardInput.Close();
                await relay.WaitForExitAsync(deadline.Token);
                Expect(relay.ExitCode == 0, "The stdio relay did not exit cleanly after EOF.");
            }
            finally
            {
                if (!relay.HasExited) { relay.Kill(entireProcessTree: true); await relay.WaitForExitAsync(); }
            }
        }
        Expect(await Once("forged", McpCall("update_ledger", new { section = "facts", op = "append", value = "x" })) == null, "Pipe accepted a forged token.");

        // Unexpected failures answer -32603 without internals, and the connection lives on.
        using (var client = await Connect())
        {
            using var reader = new StreamReader(client, new UTF8Encoding(false));
            var writer = Writer(client);
            await writer.WriteLineAsync(token);
            await writer.WriteLineAsync(McpCall("post_message", new { text = "boom" }));
            var failure = JsonDocument.Parse((await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)))!).RootElement.GetProperty("error");
            Expect(failure.GetProperty("code").GetInt32() == -32603 && !failure.GetProperty("message").GetString()!.Contains("secret") &&
                !failure.GetProperty("message").GetString()!.Contains(token), "An unexpected failure leaked internals.");
            await writer.WriteLineAsync("not json");
            Expect((await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)))!.Contains("-32600"), "Malformed input was not answered.");
            await writer.WriteLineAsync(McpCall("update_ledger", new { section = "facts", op = "append", value = "x" }));
            Expect((await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)))!.Contains("Ledger updated"), "The connection died after a failure.");
        }

        // The token line is capped at 64 characters. With a long auth timeout, only the cap can end this connection quickly.
        var capName = "rolecrew-cap-" + Guid.NewGuid().ToString("N");
        _ = CrewMcpPipe.ServeAsync(server, capName, serve.Token, TimeSpan.FromSeconds(30)).ContinueWith(_ => { });
        using (var cap = new NamedPipeClientStream(".", capName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
        {
            await cap.ConnectAsync(5000);
            using var reader = new StreamReader(cap, new UTF8Encoding(false));
            var writer = Writer(cap);
            await writer.WriteAsync(token + new string('x', 64)); // a valid token plus more, no newline
            Expect(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)) == null, "An oversized token line was not refused at the cap.");
        }
        Expect(await Once(token + new string('x', 200), McpCall("update_ledger", new { section = "facts", op = "append", value = "x" })) == null, "A long token line was accepted.");

        // A client that never authenticates is dropped.
        using (var silent = await Connect())
        {
            using var reader = new StreamReader(silent, new UTF8Encoding(false));
            Expect(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)) == null, "A silent client was answered.");
        }

        // A vanished shim cancels the call it was waiting on.
        using (var gone = await Connect())
        {
            var writer = Writer(gone);
            await writer.WriteLineAsync(token);
            await writer.WriteLineAsync(McpCall("delegate", new { agent = "ollama:x", task = "t" }));
            await Task.Delay(200);
        }
        await host.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        serve.Cancel();

        // Overlapping grants for one run: the newer turn replaces the older and survives its revoke.
        var one = server.Issue(new("run-c", "assistant", "t1", "l1"));
        var two = server.Issue(new("run-c", "assistant", "t2", "l2"));
        server.Revoke(one);
        Expect(!server.IsValid(one) && server.IsValid(two), "Overlapping turns share authority.");
        var grants = await Task.WhenAll(Enumerable.Range(0, 16).Select(i =>
            Task.Run(() => server.Issue(new("run-parallel", "assistant", $"t{i}", $"l{i}")))));
        Expect(grants.Count(server.IsValid) == 1 && server.IsValid(two), "Concurrent issuance must preserve one active grant per run.");
    }
}
