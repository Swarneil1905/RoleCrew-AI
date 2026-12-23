using System.Net;
using System.Text.Json;
using RoleCrew.Runtimes;
using RoleCrew.Runtimes.Model;

internal static class ModelContract
{
    internal static async Task Verify()
    {
        await VerifyFinishReasons();
        await VerifyRecordings();
        await VerifyCloudTools();
        RuntimeContract.Check(ModelProviders.All.Select(x => x.Id).SequenceEqual(new[] { "ollama", "openrouter", "openai", "anthropic", "gemini", "deepseek", "kimi" }), "all seven adapters registered");
        foreach (var provider in ModelProviders.All)
        {
            var wire = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", provider.Id + ".stream"));
            var handler = new FixtureHandler(wire);
            using var runtime = new ModelRuntime(new(provider.Id, "test-model"), _ => ValueTask.FromResult<string?>("fixture-secret"), handler);
            await using var session = await runtime.StartSessionAsync(new("agent"), default);
            var events = await Collect(session);
            RuntimeContract.Check(string.Concat(events.OfType<TextDelta>().Select(x => x.Text)) == "Profit €42" &&
                events.OfType<TextDelta>().Select(x => x.MessageId).Distinct().Count() == 1 &&
                events[^2] is Usage usage && usage.TokensIn == (provider.Id is "gemini" or "openrouter" ? null : 8) &&
                usage.TokensOut == (provider.Id is "gemini" or "openrouter" ? null : 3) &&
                usage.ReportedModel == (provider.Id == "gemini" ? null : "test-model") &&
                usage.ReportedUsd == (provider.Id == "openrouter" ? 0.0000123m : null) &&
                events[^1] is TurnEnded { Reason: StopReason.Completed }, provider.Id + " fixture streaming and usage");
            if (provider.Id is "deepseek" or "kimi")
            {
                await Collect(session);
                RuntimeContract.Check(!string.Join("", events).Contains("synthetic-reasoning-marker") && !handler.Body!.Contains("synthetic-reasoning-marker"), provider.Id + " reasoning metadata is excluded from text events and history");
            }
            if (provider.Id == "openrouter")
                RuntimeContract.Check(events.OfType<Usage>().Single() is { TokensIn: null, TokensOut: null, ReportedUsd: 0.0000123m }, "OpenRouter reported cost is retained without inventing a token split");
            RuntimeContract.Check(!handler.Body!.Contains("fixture-secret") && !string.Join("", events).Contains("fixture-secret"), provider.Id + " secret excluded from prompt and events");
            RuntimeContract.Check(handler.Key == (provider.Id == "ollama" ? null : "fixture-secret"), provider.Id + " scoped authentication");
            RuntimeContract.Check(handler.Path!.EndsWith(provider.Family switch { "ollama" => "/api/chat", "anthropic" => "/messages", _ => "/chat/completions" }), provider.Id + " endpoint route");
            if (provider.Id != "ollama")
            {
                handler.Wire = wire.Replace("Profit €", "fixture-").Replace("42", "secret").Replace("test-model", "fixture-secret");
                events = await Collect(session, "The pasted key is fixture-secret");
                RuntimeContract.Check(string.Concat(events.OfType<TextDelta>().Select(x => x.Text)) == "[REDACTED]" &&
                    !string.Join("", events).Contains("fixture-secret") && !handler.Body!.Contains("fixture-secret"), provider.Id + " split key, model metadata and pasted prompt redaction");
            }
            foreach (var (status, code) in new[] { (401, "provider.auth"), (403, "provider.auth"), (429, "provider.rate_limited"), (500, "provider.error"), (302, "provider.error") })
            {
                handler.Status = status;
                events = await Collect(session);
                RuntimeContract.Check(events is [Usage { TokensIn: null }, TurnEnded { Reason: StopReason.Failed } e] && e.ErrorCode == code, provider.Id + " HTTP " + status);
            }
            handler.Status = 200;
            handler.Wire = "data: {broken\n\n";
            events = await Collect(session);
            RuntimeContract.Check(events[^1] is TurnEnded { ErrorCode: "runtime.protocol" }, provider.Id + " malformed stream");
            handler.Wire = "";
            events = await Collect(session);
            RuntimeContract.Check(events[^1] is TurnEnded { ErrorCode: "provider.unreachable" }, provider.Id + " truncated stream");
            handler.Wait = true;
            var pending = Collect(session);
            await handler.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await session.CancelAsync(default);
            events = await pending.WaitAsync(TimeSpan.FromSeconds(2));
            RuntimeContract.Check(events is [Usage, TurnEnded { Reason: StopReason.Cancelled }], provider.Id + " cancellation");
            handler.Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using var caller = new CancellationTokenSource();
            pending = Collect(session, ct: caller.Token);
            await handler.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await RuntimeContract.MustReject(() => Collect(session));
            caller.Cancel();
            events = await pending.WaitAsync(TimeSpan.FromSeconds(2));
            RuntimeContract.Check(events is [Usage, TurnEnded { Reason: StopReason.Cancelled }], provider.Id + " caller cancellation and overlap fencing");
            handler.Wait = false;
            handler.Wire = provider.Family switch
            {
                "ollama" => "{\"done\":true}",
                "anthropic" => "data: {\"type\":\"message_stop\"}\n\n",
                _ => "data: [DONE]\n\n"
            };
            events = await Collect(session);
            RuntimeContract.Check(events is [Usage { TokensIn: null, TokensOut: null, ReportedUsd: null, ReportedModel: null }, TurnEnded { Reason: StopReason.Failed, ErrorCode: "provider.empty_reply" }], provider.Id + " empty reply fails with unknown usage");
            handler.Wire = wire[..wire.IndexOf('\n', wire.IndexOf("Profit €", StringComparison.Ordinal))] + "\n\n";
            events = await Collect(session);
            RuntimeContract.Check(events.OfType<TextDelta>().Any() && events[^1] is TurnEnded { ErrorCode: "provider.unreachable" } && events.OfType<TurnEnded>().Count() == 1, provider.Id + " partial output survives dropped stream");
            handler.ThrowNetwork = true;
            events = await Collect(session);
            RuntimeContract.Check(events is [Usage, TurnEnded { ErrorCode: "provider.unreachable" }], provider.Id + " network exception normalized");
            handler.ThrowNetwork = false;
            RuntimeContract.Check((await runtime.ProbeAsync(default)).Available, provider.Id + " fixture probe");
            handler.Wire = provider.Family switch
            {
                "ollama" => "{\"message\":{\"tool_calls\":[{}]},\"done\":true}",
                "anthropic" => "data: {\"type\":\"content_block_start\",\"content_block\":{\"type\":\"tool_use\"}}\n\n",
                _ => "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{}]}}]}\n\n"
            };
            events = await Collect(session);
            RuntimeContract.Check(events is [Usage, TurnEnded { ErrorCode: "runtime.protocol" }], provider.Id + " unsolicited tools cannot execute");
            if (provider.Id != "ollama")
            {
                using var missing = new ModelRuntime(new(provider.Id, "test-model"), _ => ValueTask.FromResult<string?>(null), new FixtureHandler(wire));
                await using var noKey = await missing.StartSessionAsync(new("agent"), default);
                events = await Collect(noKey);
                RuntimeContract.Check(events is [Usage, TurnEnded { ErrorCode: "provider.auth" }], provider.Id + " missing key fails closed");
            }
            // QA-02: a server that never answers ends the turn with provider.timeout instead of holding the run open.
            var silent = new FixtureHandler(wire) { Wait = true };
            using (var quiet = new ModelRuntime(new(provider.Id, "test-model", FirstFrameTimeout: TimeSpan.FromMilliseconds(200)),
                _ => ValueTask.FromResult<string?>("fixture-secret"), silent))
            {
                await using var stalled = await quiet.StartSessionAsync(new("agent"), default);
                events = await Collect(stalled).WaitAsync(TimeSpan.FromSeconds(5));
                RuntimeContract.Check(events is [Usage, TurnEnded { ErrorCode: "provider.timeout" }], provider.Id + " silent server times out");
            }
        }
        var profile = Path.Combine(Path.GetTempPath(), "RoleCrew-model-fixture-" + Guid.NewGuid());
        var credentials = new ProfileCredentials(profile);
        try
        {
            credentials.Write("primary", "fixture-secret");
            credentials.Write("secondary", "other-fixture-secret");
            var fixture = new FixtureHandler(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "openai.stream")));
            using var runtime = ModelRuntime.ForProfile(new("openai", "test-model"), profile, "primary", fixture);
            await using var session = await runtime.StartSessionAsync(new("agent"), default);
            await Collect(session, "Pasted fixture-secret and other-fixture-secret");
            RuntimeContract.Check(!fixture.Body!.Contains("fixture-secret") && fixture.Key == "fixture-secret", "profile factory resolves auth and scrubs all profile credentials from prompts");
            foreach (var provider in ModelProviders.All)
            {
                credentials.Write("secondary", "secondary-profile-value");
                var wire = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", provider.Id + ".stream"))
                    .Replace("Profit €", "safe secondary-pro").Replace("42", "file-value fixture-secret tail")
                    .Replace("test-model", "secondary-profile-value");
                using var protectedRuntime = ModelRuntime.ForProfile(new(provider.Id, "test-model"), profile, "primary", new FixtureHandler(wire));
                await using var protectedSession = await protectedRuntime.StartSessionAsync(new("agent"), default);
                await using var chunks = protectedSession.SendAsync(new("redaction", "Review"), default).GetAsyncEnumerator();
                RuntimeContract.Check(await chunks.MoveNextAsync() && chunks.Current is TextDelta { Text: "safe " }, provider.Id + " safe prefix streams without waiting for completion");
                var redacted = new List<RuntimeEvent> { chunks.Current };
                credentials.Delete("secondary");
                while (await chunks.MoveNextAsync()) redacted.Add(chunks.Current);
                RuntimeContract.Check(string.Concat(redacted.OfType<TextDelta>().Select(x => x.Text)) == "safe [REDACTED] [REDACTED] tail" &&
                    redacted.OfType<Usage>().Single().ReportedModel == (provider.Id == "gemini" ? null : "[REDACTED]"), provider.Id + " all profile keys redacted across chunks using stable turn snapshot");
            }
        }
        finally { credentials.Delete("primary"); credentials.Delete("secondary"); }
        foreach (var provider in new[] { "ollama", "openai" })
        foreach (var failure in new Exception[] { new System.ComponentModel.Win32Exception(5), new UnauthorizedAccessException("synthetic key"), new InvalidDataException("synthetic key") })
        {
            var fixture = new FixtureHandler("");
            using var runtime = new ModelRuntime(new(provider, "test-model"), _ => ValueTask.FromResult<string?>("fixture-secret"), fixture,
                snapshotSecrets: () => throw failure);
            await using var session = await runtime.StartSessionAsync(new("agent"), default);
            var events = await Collect(session);
            RuntimeContract.Check(events is [Usage, TurnEnded { ErrorCode: "provider.auth" }] && fixture.Path == null,
                provider + " vault " + failure.GetType().Name + " fails closed before HTTP");
        }
    }

    private static async Task VerifyRecordings()
    {
        // Expected hashes are computed from the public cassette's answer text before sanitizing.
        var cases = new[]
        {
            ("openai", "gpt-5-2025-08-07", 13, 11, (decimal?)null, "BDFF8C417AB50E95E95CCE16035A3799C7E00104DE4A7B3453F06728C620FAF7"),
            ("openrouter", "x-ai/grok-4", 687, 187, 0.00333825m, "0C4F64036387F98533E92116D4A920DAB2FBC018875AF0A11DCEECD661A14ABF"),
            ("anthropic", "claude-sonnet-5-5", 16, 1257, (decimal?)null, "2DC4CE8F78C19C33E3FBF267E0D4D5F2195AF607289AE3A0042B7B1167BF5039"),
            ("gemini", "gemini-3.1-flash-lite", 14, 110, (decimal?)null, "443F9024F668D8662AA8EE3FF8601BDC8464B4E02CC4DA47DDC9FA532E0641EC"),
            ("deepseek", "deepseek-v4-flash", 90, 303, (decimal?)null, "5541FD98E0682BDD446074459D0DE4D5169B4D6BA3FB4746E4E1B19A9EAC71B0"),
            ("kimi", "kimi-k3", 92, 79, (decimal?)null, "A386B3C9B4B4786DF5BB6474BAB0A62B8476E2F3F9C8A6433ACA40152840F6B7"),
        };
        foreach (var (provider, model, tokensIn, tokensOut, cost, answerHash) in cases)
        {
            var wire = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", provider + "-recorded.stream"));
            using var runtime = new ModelRuntime(new(provider, model), _ => ValueTask.FromResult<string?>("fixture-secret"), new FixtureHandler(wire));
            await using var session = await runtime.StartSessionAsync(new("recorded"), default);
            var events = await Collect(session);
            var answer = string.Concat(events.OfType<TextDelta>().Select(x => x.Text));
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(answer)));
            RuntimeContract.Check(hash == answerHash && events[^1] is TurnEnded { Reason: StopReason.Completed } && events.OfType<TurnEnded>().Count() == 1,
                provider + " captured SSE framing and exact answer replay");
            RuntimeContract.Check(events.OfType<Usage>().Single() with { FinishReason = null } == new Usage(tokensIn, tokensOut, cost, model),
                provider + " captured usage replaces running totals without double counting");
        }
        var ollamaWire = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "ollama-recorded.stream"));
        using var ollama = new ModelRuntime(new("ollama", "qwen2.5:1.5b"), _ => ValueTask.FromResult<string?>(null), new FixtureHandler(ollamaWire));
        await using var local = await ollama.StartSessionAsync(new("recorded"), default);
        var localEvents = await Collect(local);
        RuntimeContract.Check(string.Concat(localEvents.OfType<TextDelta>().Select(x => x.Text)) == "Ready" &&
            localEvents[^2] is Usage { TokensIn: 37, TokensOut: 2, ReportedModel: "qwen2.5:1.5b", ReportedUsd: null } &&
            localEvents[^1] is TurnEnded { Reason: StopReason.Completed }, "Ollama captured local NDJSON and usage replay");
    }

    private static async Task VerifyFinishReasons()
    {
        foreach (var provider in ModelProviders.All)
        foreach (var (text, limited, code) in new[] { ("", false, "provider.empty_reply"), (" \n\t", false, "provider.empty_reply"),
            ("", true, "provider.empty_length"), ("unfinished", true, "provider.cut_off") })
        {
            var reason = limited ? provider.Family == "anthropic" ? "max_tokens" : "length" : "stop";
            string Sse(object data) => "data: " + JsonSerializer.Serialize(data) + "\n\n";
            var wire = provider.Family switch
            {
                "ollama" => JsonSerializer.Serialize(new { done = true, done_reason = reason, message = new { content = text, thinking = "hidden" } }),
                "anthropic" => Sse(new { type = "content_block_delta", delta = new { type = "text_delta", text } }) +
                    Sse(new { type = "message_delta", delta = new { stop_reason = reason } }) + Sse(new { type = "message_stop" }),
                _ => Sse(new { choices = new[] { new { delta = new { content = text, reasoning_content = "hidden" }, finish_reason = reason } } }) +
                    "data: [DONE]\n\n"
            };
            var handler = new FixtureHandler(wire);
            using var runtime = new ModelRuntime(new(provider.Id, "test-model", DisableThinking: limited), _ => ValueTask.FromResult<string?>("fixture-secret"), handler);
            await using var session = await runtime.StartSessionAsync(new("agent"), default);
            var events = await Collect(session);
            if (provider.Family == "ollama")
            {
                using var body = JsonDocument.Parse(handler.Body!);
                var set = body.RootElement.TryGetProperty("think", out var think);
                RuntimeContract.Check(set == limited && (!set || !think.GetBoolean()), "Only disable thinking for a supported model.");
            }
            RuntimeContract.Check(events.OfType<Usage>().Single().FinishReason == reason &&
                events[^1] is TurnEnded { Reason: StopReason.Failed } failure && failure.ErrorCode == code &&
                string.Concat(events.OfType<TextDelta>().Select(e => e.Text)).Trim() == text.Trim(), provider.Id + " " + code);
        }
    }

    // Each family sends tools in its own native format.
    private static async Task VerifyCloudTools()
    {
        var schema = JsonSerializer.SerializeToElement(new { type = "object", properties = new { path = new { type = "string" } }, required = new[] { "path" } });
        var tools = new[] { new ToolDefinition("read_file", "Read a file.", schema) };
        var wires = new Dictionary<string, string>
        {
            ["openai"] = string.Join("\n\n", new[] {
                "data: {\"model\":\"test-model\",\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_1\",\"type\":\"function\",\"function\":{\"name\":\"read_file\",\"arguments\":\"\"}}]}}]}",
                "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"{\\\"path\\\":\"}}]}}]}",
                "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"\\\"a.txt\\\"}\"}}]}}]}",
                "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"tool_calls\"}]}",
                "data: {\"choices\":[],\"usage\":{\"prompt_tokens\":8,\"completion_tokens\":3}}",
                "data: [DONE]", ""}),
            ["anthropic"] = string.Join("\n\n", new[] {
                "data: {\"type\":\"message_start\",\"message\":{\"model\":\"test-model\",\"usage\":{\"input_tokens\":8,\"output_tokens\":1}}}",
                "data: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"tool_use\",\"id\":\"toolu_1\",\"name\":\"read_file\",\"input\":{}}}",
                "data: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"{\\\"path\\\":\"}}",
                "data: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"\\\"a.txt\\\"}\"}}",
                "data: {\"type\":\"content_block_stop\",\"index\":0}",
                "data: {\"type\":\"message_delta\",\"usage\":{\"output_tokens\":3}}",
                "data: {\"type\":\"message_stop\"}", ""})
        };
        wires["ollama"] = JsonSerializer.Serialize(new { done = true, done_reason = "stop", prompt_eval_count = 8, eval_count = 3,
            message = new { content = "", tool_calls = new[] { new { function = new { name = "read_file", arguments = new { path = "a.txt" } } } } } });
        foreach (var provider in ModelProviders.All)
        {
            var handler = new FixtureHandler(wires[provider.Family]);
            using var runtime = new ModelRuntime(new(provider.Id, "test-model"), _ => ValueTask.FromResult<string?>("fixture-secret"), handler);
            string? calledWith = null;
            await using var session = await runtime.StartSessionAsync(new("agent")
            {
                Tools = tools,
                Invoke = (name, args, _) => { calledWith = name + ":" + args.GetProperty("path").GetString(); return Task.FromResult(new ToolResult("file text")); }
            }, default);
            var events = await Collect(session);
            var tool = JsonDocument.Parse(handler.Body!).RootElement.GetProperty("tools")[0];
            RuntimeContract.Check(provider.Family == "anthropic"
                ? tool.GetProperty("name").GetString() == "read_file" && tool.TryGetProperty("input_schema", out _) && !tool.TryGetProperty("function", out _)
                : tool.GetProperty("function").GetProperty("name").GetString() == "read_file", provider.Id + " native tool format");
            RuntimeContract.Check(calledWith == "read_file:a.txt" &&
                events.OfType<ToolCallStarted>().Single() is { Name: "read_file" } &&
                events.OfType<ToolCallCompleted>().Single().Ok &&
                events.OfType<ToolResultsReady>().Single().NextPacket.Contains("read_file returned\nfile text") &&
                events.OfType<Usage>().Single() is { TokensIn: 8, TokensOut: 3 } &&
                events[^1] is TurnEnded { Reason: StopReason.Completed }, provider.Id + " streamed tool call round trip");
            var limited = wires[provider.Family].Replace("\"stop\"", "\"length\"").Replace("\"tool_calls\"}", "\"length\"}")
                .Replace("\"type\":\"message_delta\"", "\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"max_tokens\"}");
            using var shortRun = new ModelRuntime(new(provider.Id, "test-model"), _ => ValueTask.FromResult<string?>("fixture-secret"), new FixtureHandler(limited));
            await using var truncated = await shortRun.StartSessionAsync(new("agent")
            {
                Tools = tools, Invoke = (_, _, _) => throw new Exception("Never execute a truncated tool call.")
            }, default);
            var incomplete = await Collect(truncated);
            RuntimeContract.Check(!incomplete.OfType<ToolCallStarted>().Any() && incomplete[^1] is TurnEnded { ErrorCode: "provider.empty_length" },
                provider.Id + " does not execute a tool when the reply hit its length limit");
        }
    }

    private static async Task<List<RuntimeEvent>> Collect(IAgentSession session, string text = "Review", CancellationToken ct = default)
    {
        var events = new List<RuntimeEvent>();
        await foreach (var e in session.SendAsync(new(Guid.NewGuid().ToString(), text), ct)) events.Add(e);
        if (events.LastOrDefault() is not TurnEnded end)
            throw new InvalidOperationException("The model stream closed without a terminal event.");
        TurnContract.Verify(events, end.Reason);
        return events;
    }

    private sealed class FixtureHandler(string wire) : HttpMessageHandler
    {
        public string Wire = wire;
        public int Status = 200;
        public string? Body, Key, Path;
        public bool Wait, ThrowNetwork;
        public TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (ThrowNetwork) throw new HttpRequestException("fixture-secret");
            Body = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
            Path = request.RequestUri!.AbsolutePath;
            Key = request.Headers.Authorization?.Parameter ?? (request.Headers.TryGetValues("x-api-key", out var keys) ? keys.Single() : null);
            if (Wait) { Entered.TrySetResult(); await Task.Delay(Timeout.Infinite, ct); }
            return new((HttpStatusCode)Status) { Content = new StringContent(Status == 200 ? Wire : "fixture-secret") };
        }
    }
}
