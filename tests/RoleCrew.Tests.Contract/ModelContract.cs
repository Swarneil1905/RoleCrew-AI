using System.Net;
using System.Text.Json;
using RoleCrew.Runtimes;
using RoleCrew.Runtimes.Model;

internal static class ModelContract
{
    internal static async Task Verify()
    {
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
            RuntimeContract.Check(events is [Usage { TokensIn: null, TokensOut: null, ReportedUsd: null, ReportedModel: null }, TurnEnded { Reason: StopReason.Completed }], provider.Id + " unknown usage remains unknown");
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

    private static async Task<List<RuntimeEvent>> Collect(IAgentSession session, string text = "Review", CancellationToken ct = default)
    {
        var events = new List<RuntimeEvent>();
        await foreach (var e in session.SendAsync(new(Guid.NewGuid().ToString(), text), ct)) events.Add(e);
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
