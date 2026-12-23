using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RoleCrew.Domain;

namespace RoleCrew.Runtimes.Model;

public sealed record ModelProvider(string Id, string Family, string Endpoint);
/// <param name="FirstFrameTimeout">How long to wait for the first streamed frame. Default: 5 minutes for Ollama (a cold model loads first), 2 minutes for cloud.</param>
/// <param name="StallTimeout">How long a started stream may go quiet before the turn fails. Default: 2 minutes.</param>
public sealed record ProviderConfiguration(string ProviderId, string Model, string? Endpoint = null, int MaxTokens = 4096,
    TimeSpan? FirstFrameTimeout = null, TimeSpan? StallTimeout = null, bool DisableThinking = false);

public static class ModelProviders
{
    public static IReadOnlyList<ModelProvider> All { get; } = Array.AsReadOnly<ModelProvider>([
        new("ollama", "ollama", "http://localhost:11434"),
        new("openrouter", "openai", "https://openrouter.ai/api/v1"),
        new("openai", "openai", "https://api.openai.com/v1"),
        new("anthropic", "anthropic", "https://api.anthropic.com/v1"),
        new("gemini", "openai", "https://generativelanguage.googleapis.com/v1beta/openai"),
        new("deepseek", "openai", "https://api.deepseek.com"),
        new("kimi", "openai", "https://api.moonshot.ai/v1")
    ]);
}

/// <summary>HTTP text runtime. Credentials are resolved per request inside the core process.</summary>
public sealed class ModelRuntime : IAgentRuntime, IDisposable
{
    public static ModelRuntime ForProfile(ProviderConfiguration config, string profilePath, string connectionId,
        HttpMessageHandler? handler = null)
    {
        var credentials = new ProfileCredentials(profilePath);
        return new(config, ct => { ct.ThrowIfCancellationRequested(); return ValueTask.FromResult(credentials.Read(connectionId)); }, handler, snapshotSecrets: credentials.SnapshotSecrets);
    }

    private readonly ProviderConfiguration config;
    private readonly ModelProvider provider;
    private readonly Uri endpoint;
    private readonly HttpClient http;
    private readonly Func<CancellationToken, ValueTask<string?>> resolveApiKey;
    private readonly Func<string, string> scrub;
    private readonly Func<IReadOnlyList<string>> snapshotSecrets;

    public ModelRuntime(ProviderConfiguration config, Func<CancellationToken, ValueTask<string?>> resolveApiKey,
        HttpMessageHandler? handler = null, Func<string, string>? scrub = null, Func<IReadOnlyList<string>>? snapshotSecrets = null)
    {
        this.config = config;
        provider = ModelProviders.All.SingleOrDefault(x => x.Id == config.ProviderId)
            ?? throw new ArgumentException("Unknown model provider.", nameof(config));
        if (string.IsNullOrWhiteSpace(config.Model) || config.MaxTokens <= 0) throw new ArgumentException("Model and positive token limit are required.", nameof(config));
        endpoint = new Uri((config.Endpoint ?? provider.Endpoint).TrimEnd('/') + "/");
        if (endpoint.UserInfo.Length != 0 || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0 ||
            (endpoint.Scheme != "https" && !(provider.Id == "ollama" && endpoint.Scheme == "http")))
            throw new ArgumentException("Use HTTPS for cloud providers and an endpoint without credentials, query or fragment.", nameof(config));
        this.resolveApiKey = resolveApiKey;
        this.scrub = scrub ?? (text => text);
        this.snapshotSecrets = snapshotSecrets ?? (() => []);
        // Redirects must never forward the credential to a different origin.
        http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(5) })
            { Timeout = Timeout.InfiniteTimeSpan };
    }

    public RuntimeKind Kind => RuntimeKind.Http;
    public void Dispose() => http.Dispose();

    public async Task<RuntimeProbe> ProbeAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var request = await Request(HttpMethod.Get, provider.Id == "ollama" ? "api/tags" : "models", null, timeout.Token);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            return new(response.IsSuccessStatusCode);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or ProviderFailure || CredentialFailure(e)) { return new(false); }
    }

    public Task<IAgentSession> StartSessionAsync(SessionStart start, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<IAgentSession>(new Session(this, start));
    }

    private static bool CredentialFailure(Exception e) => e is System.ComponentModel.Win32Exception or
        UnauthorizedAccessException or System.Security.SecurityException or PlatformNotSupportedException or InvalidDataException;

    private async Task<HttpRequestMessage> Request(HttpMethod method, string path, JsonObject? body, CancellationToken ct, string? key = null)
    {
        if (provider.Id != "ollama")
        {
            key ??= await resolveApiKey(ct);
            if (string.IsNullOrEmpty(key) || key.Contains('\r') || key.Contains('\n')) throw new ProviderFailure("provider.auth");
        }
        var request = new HttpRequestMessage(method, new Uri(endpoint, path));
        if (provider.Family == "anthropic")
        {
            request.Headers.Add("x-api-key", key);
            request.Headers.Add("anthropic-version", "2023-06-01");
        }
        else if (provider.Id != "ollama") request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        if (body != null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        return request;
    }

    private sealed class Session(ModelRuntime owner, SessionStart start) : IAgentSession
    {
        private readonly List<(string Role, string Text)> history = [];
        private readonly object gate = new();
        private CancellationTokenSource? active;
        private bool disposed;

        public Task RespondAsync(string requestId, ApprovalDecision decision, CancellationToken ct) =>
            throw new InvalidOperationException("There is no pending permission request.");

        public Task CancelAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (gate) active?.Cancel();
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            lock (gate) { disposed = true; active?.Cancel(); }
            return ValueTask.CompletedTask;
        }

        public async IAsyncEnumerable<RuntimeEvent> SendAsync(TurnInput input, [EnumeratorCancellation] CancellationToken ct)
        {
            CancellationTokenSource turn;
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (active != null) throw new InvalidOperationException("A turn is already active.");
                active = turn = CancellationTokenSource.CreateLinkedTokenSource(ct);
            }
            var state = new TurnState(input.TurnId);
            try
            {
                await using var stream = Generate(input, state, turn.Token).GetAsyncEnumerator();
                TurnEnded? failure = null;
                while (true)
                {
                    bool next = false;
                    try { next = await stream.MoveNextAsync(); }
                    catch (OperationCanceledException) { failure = new(turn.IsCancellationRequested ? StopReason.Cancelled : StopReason.Failed, turn.IsCancellationRequested ? null : "provider.unreachable"); }
                    catch (ProviderFailure e) { failure = new(StopReason.Failed, e.Code); }
                    catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { failure = new(StopReason.Failed, "runtime.protocol"); }
                    catch (Exception e) when (e is IOException or HttpRequestException) { failure = new(StopReason.Failed, "provider.unreachable"); }
                    if (!next) break;
                    yield return stream.Current;
                }
                yield return new Usage(state.Input, state.Output, state.Cost, state.Model == null ? null : state.Scrub(state.Model))
                    { FinishReason = state.FinishReason, ErrorCode = failure?.ErrorCode };
                yield return failure ?? new TurnEnded(StopReason.Completed);
            }
            finally
            {
                lock (gate) { active = null; turn.Dispose(); }
            }
        }

        private async IAsyncEnumerable<RuntimeEvent> Generate(TurnInput input, TurnState state, [EnumeratorCancellation] CancellationToken ct)
        {
            string? key;
            string[] secrets;
            try
            {
                key = owner.provider.Id == "ollama" ? null : await owner.resolveApiKey(ct);
                if (owner.provider.Id != "ollama" && string.IsNullOrEmpty(key)) throw new ProviderFailure("provider.auth");
                secrets = owner.snapshotSecrets().Append(key).Where(x => !string.IsNullOrEmpty(x)).Select(x => x!)
                    .Distinct(StringComparer.Ordinal).OrderByDescending(x => x.Length).ToArray();
            }
            catch (Exception e) when (CredentialFailure(e)) { throw new ProviderFailure("provider.auth"); }
            string Scrub(string text)
            {
                var redactor = new SecretStream(secrets);
                return owner.scrub(redactor.Append(text) + redactor.Finish());
            }
            state.Scrub = Scrub;
            state.Id = Scrub(state.Id);
            var messages = new JsonArray();
            foreach (var (role, text) in history.Append(("user", input.Text)))
                messages.Add(new JsonObject { ["role"] = role, ["content"] = Scrub(text) });
            var tools = start.Tools is { Count: > 0 } && start.Invoke != null ? start.Tools : null;
            var answer = new StringBuilder();
            var body = new JsonObject { ["model"] = owner.config.Model, ["stream"] = true, ["messages"] = messages.DeepClone() };
            if (owner.provider.Family == "ollama")
            {
                body["options"] = new JsonObject { ["num_predict"] = owner.config.MaxTokens };
                if (owner.config.DisableThinking) body["think"] = false;
            }
            else body["max_tokens"] = owner.config.MaxTokens;
            if (tools != null) body["tools"] = new JsonArray(tools.Select(t => owner.provider.Family == "anthropic"
                ? (JsonNode)new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["input_schema"] = JsonNode.Parse(t.InputSchema.GetRawText()) }
                : new JsonObject { ["type"] = "function",
                    ["function"] = new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["parameters"] = JsonNode.Parse(t.InputSchema.GetRawText()) } }).ToArray());
            if (owner.provider.Family == "openai") body["stream_options"] = new JsonObject { ["include_usage"] = true };
            if (owner.provider.Id == "openrouter") body["provider"] = new JsonObject { ["allow_fallbacks"] = false };
            var path = owner.provider.Family switch { "ollama" => "api/chat", "anthropic" => "messages", _ => "chat/completions" };
            using var request = await owner.Request(HttpMethod.Post, path, body, ct, key);
            // QA-02: a model that never answers fails the turn with a reason instead of leaving the run open forever.
            var first = owner.config.FirstFrameTimeout ?? (owner.provider.Family == "ollama" ? TimeSpan.FromMinutes(5) : TimeSpan.FromMinutes(2));
            var stall = owner.config.StallTimeout ?? TimeSpan.FromMinutes(2);
            HttpResponseMessage sent;
            using (var waiting = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                waiting.CancelAfter(first);
                try { sent = await owner.http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, waiting.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ProviderFailure("provider.timeout"); }
            }
            using var response = sent;
            if (!response.IsSuccessStatusCode) throw new ProviderFailure((int)response.StatusCode switch
            {
                401 or 403 => "provider.auth", 402 => "provider.payment", 404 => "provider.model_unavailable",
                429 => "provider.rate_limited", 400 or 413 or 422 => "provider.unsupported", _ => "provider.error"
            });
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
            var redactor = new SecretStream(secrets);
            state.Done = false;
            state.AllowTools = tools != null;
            await foreach (var frame in Frames(reader, owner.provider.Family == "ollama", first, stall, ct))
            {
                if (frame == "[DONE]") { state.Done = true; break; }
                var json = JsonNode.Parse(frame) as JsonObject ?? throw new JsonException();
                var piece = Parse(json, state, owner.provider.Family);
                if (piece != null)
                {
                    var safe = owner.scrub(redactor.Append(piece));
                    if (safe.Length > 0) { answer.Append(safe); yield return new TextDelta(state.Id, safe); }
                }
                if (state.Done) break;
            }
            if (!state.Done) throw new ProviderFailure("provider.unreachable");
            var tail = owner.scrub(redactor.Finish());
            if (tail.Length > 0) { answer.Append(tail); yield return new TextDelta(state.Id, tail); }
            var empty = string.IsNullOrWhiteSpace(answer.ToString());
            // Never run a partially generated tool call, even if its arguments happen to parse.
            if (state.FinishReason is "length" or "max_tokens")
                throw new ProviderFailure(empty ? "provider.empty_length" : "provider.cut_off");
            state.FlushCalls();
            if (empty && state.Calls.Count == 0) throw new ProviderFailure("provider.empty_reply");
            if (state.Calls.Count > 0)
            {
                var followUp = new StringBuilder("Use the completed crew tool results to answer the owner's task. Call a tool only if more work remains.\n\nTask\n")
                    .Append(Scrub(input.Text));
                foreach (var call in state.Calls)
                {
                    var id = "call-" + Guid.NewGuid().ToString("N");
                    yield return new ToolCallStarted(id, call.Name, call.Arguments);
                    string text;
                    bool ok = true, endBatch = false;
                    try { (text, endBatch) = await start.Invoke!(call.Name, call.Arguments, ct); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception error) when (error is FormatException or TimeoutException) { ok = false; text = error.Message; }
                    catch (Exception) { ok = false; text = "The crew tool could not complete this request."; }
                    text = Scrub(text);
                    yield return new ToolCallCompleted(id, ok, JsonSerializer.SerializeToElement(text));
                    if (ok && call.Name is "ask_human" or "request_review") yield break;
                    followUp.Append("\n\n").Append(call.Name).Append(ok ? " returned\n" : " failed\n").Append(text);
                    // After an owner rejection, return the note before any queued call can supersede it.
                    if (endBatch) break;
                }
                // The owner sees the exact next packet before another request is made.
                yield return new ToolResultsReady(followUp.ToString());
            }
            history.Add(("user", Scrub(input.Text)));
            history.Add(("assistant", answer.ToString()));
            state.Model = state.Model == null ? null : Scrub(state.Model);
        }
    }

    private static string? Parse(JsonObject e, TurnState s, string family)
    {
        if (e["error"] != null || e["type"]?.GetValue<string>() == "error") throw new ProviderFailure("provider.error");
        if (family == "ollama")
        {
            if (e["message"]?["tool_calls"] is JsonArray { Count: > 0 } calls)
            {
                if (!s.AllowTools) throw new ProviderFailure("runtime.protocol");
                foreach (var call in calls)
                {
                    var fn = call?["function"] as JsonObject ?? throw new JsonException();
                    var args = fn["arguments"];
                    if (args is JsonValue text && text.TryGetValue<string>(out var raw)) args = JsonNode.Parse(raw);
                    if (args is not JsonObject) args = new JsonObject();
                    s.Calls.Add(new(fn["name"]?.GetValue<string>() ?? throw new JsonException(), JsonSerializer.SerializeToElement(args)));
                }
            }
            s.Model ??= e["model"]?.GetValue<string>();
            s.Done = e["done"]?.GetValue<bool>() == true;
            s.Finish(e["done_reason"]);
            if (s.Done) { s.Input = Count(e["prompt_eval_count"]); s.Output = Count(e["eval_count"]); }
            return e["message"]?["content"]?.GetValue<string>();
        }
        if (family == "anthropic")
        {
            switch (e["type"]?.GetValue<string>())
            {
                case "message_start":
                    s.Model = e["message"]?["model"]?.GetValue<string>();
                    s.Input = Count(e["message"]?["usage"]?["input_tokens"]);
                    s.Output = Count(e["message"]?["usage"]?["output_tokens"]); break;
                case "content_block_start" when (e["content_block"]?["type"]?.GetValue<string>() == "tool_use"):
                    if (!s.AllowTools) throw new ProviderFailure("runtime.protocol");
                    s.Partial[Count(e["index"]) ?? 0] = new() { Name = e["content_block"]?["name"]?.GetValue<string>() };
                    break;
                case "content_block_delta":
                    if (e["delta"]?["type"]?.GetValue<string>() == "input_json_delta")
                    {
                        if (!s.AllowTools || !s.Partial.TryGetValue(Count(e["index"]) ?? 0, out var block)) throw new ProviderFailure("runtime.protocol");
                        block.Args.Append(e["delta"]?["partial_json"]?.GetValue<string>());
                        return null;
                    }
                    return e["delta"]?["text"]?.GetValue<string>();
                case "message_delta":
                    s.Finish(e["delta"]?["stop_reason"]);
                    s.Output = Count(e["usage"]?["output_tokens"]) ?? s.Output;
                    break;
                case "message_stop": s.Done = true; break;
            }
            return null;
        }
        s.Model ??= e["model"]?.GetValue<string>();
        if (e["usage"] is { } usage)
        {
            s.Input = Count(usage["prompt_tokens"]); s.Output = Count(usage["completion_tokens"]);
            s.Cost = usage["cost"]?.GetValue<decimal>();
            if (s.Cost < 0) throw new JsonException();
        }
        var choice = e["choices"]?.AsArray().FirstOrDefault();
        s.Finish(choice?["finish_reason"]);
        if (choice?["delta"]?["function_call"] != null) throw new ProviderFailure("runtime.protocol");
        if (choice?["delta"]?["tool_calls"] is JsonArray { Count: > 0 } fragments)
        {
            if (!s.AllowTools) throw new ProviderFailure("runtime.protocol");
            foreach (var fragment in fragments)
            {
                var slot = s.Partial.TryGetValue(Count(fragment?["index"]) ?? 0, out var open) ? open : s.Partial[Count(fragment?["index"]) ?? 0] = new();
                slot.Name ??= fragment?["function"]?["name"]?.GetValue<string>();
                slot.Args.Append(fragment?["function"]?["arguments"]?.GetValue<string>());
            }
        }
        return choice?["delta"]?["content"]?.GetValue<string>();
    }

    private static int? Count(JsonNode? value)
    {
        var count = value?.GetValue<int>();
        if (count < 0) throw new JsonException();
        return count;
    }

    private static async IAsyncEnumerable<string> Frames(StreamReader reader, bool ndjson, TimeSpan first, TimeSpan stall,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var data = new StringBuilder();
        var wait = first;
        while (true)
        {
            string? line;
            using (var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                quiet.CancelAfter(wait);
                try { line = await reader.ReadLineAsync(quiet.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ProviderFailure("provider.timeout"); }
            }
            if (line == null) break;
            wait = stall;
            if (ndjson) { if (line.Length > 0) yield return line; continue; }
            if (line.Length == 0 && data.Length > 0) { yield return data.ToString(); data.Clear(); }
            else if (line.StartsWith("data:", StringComparison.Ordinal)) { if (data.Length > 0) data.Append('\n'); data.Append(line[5..].TrimStart(' ')); }
        }
        if (data.Length > 0) yield return data.ToString();
    }

    private sealed class TurnState(string id)
    {
        public string Id = id;
        public string? Model;
        public int? Input, Output;
        public decimal? Cost;
        public bool Done;
        public string? FinishReason;
        // Only protocol vocabulary may leave the adapter, never provider-supplied free text.
        public void Finish(JsonNode? value)
        {
            if (value?.GetValue<string>() is not { } reason) return;
            FinishReason = reason switch
            {
                "stop" or "length" or "max_tokens" or "end_turn" or "tool_calls" or "tool_use" or
                "stop_sequence" or "content_filter" or "refusal" or "pause_turn" => reason,
                _ => "other"
            };
        }
        public bool AllowTools;
        public List<PendingCall> Calls = [];
        // Cloud tool calls arrive as fragments; they become calls once the stream ends.
        public SortedDictionary<int, Fragment> Partial = [];
        public void FlushCalls()
        {
            foreach (var part in Partial.Values)
            {
                var raw = Scrub(part.Args.ToString());
                var args = raw.Length == 0 ? new JsonObject() : JsonNode.Parse(raw) as JsonObject ?? throw new JsonException();
                Calls.Add(new(part.Name ?? throw new JsonException(), JsonSerializer.SerializeToElement(args)));
            }
            Partial.Clear();
        }
        public Func<string, string> Scrub = text => text;
    }
    private sealed class Fragment { public string? Name; public StringBuilder Args = new(); }
    private sealed record PendingCall(string Name, JsonElement Arguments);
    private sealed class ProviderFailure(string code) : Exception(code) { public string Code { get; } = code; }

    // Retain only a possible secret prefix (at most longest-key-length minus one).
    // Longer overlapping keys must be resolved before emitting a shorter match.
    private sealed class SecretStream(IReadOnlyList<string> secrets)
    {
        private string pending = "";
        public string Append(string text)
        {
            pending += text;
            return Drain(false);
        }
        private string Drain(bool final)
        {
            var safe = new StringBuilder();
            int offset = 0;
            while (offset < pending.Length)
            {
                var remaining = pending.AsSpan(offset);
                string? match = null;
                bool prefix = false;
                foreach (var secret in secrets)
                {
                    if (remaining.StartsWith(secret, StringComparison.Ordinal)) { match ??= secret; }
                    else if (secret.AsSpan().StartsWith(remaining, StringComparison.Ordinal)) prefix = true;
                }
                if (prefix && !final) break;
                if (match != null) { safe.Append("[REDACTED]"); offset += match.Length; }
                else safe.Append(pending[offset++]);
            }
            pending = pending[offset..];
            return safe.ToString();
        }
        public string Finish() => Drain(true);
    }
}
