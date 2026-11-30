using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using RoleCrew.Domain;

namespace RoleCrew.Runtimes.Codex;

public sealed record CodexRuntimeOptions(string Executable, string WorkingDirectory,
    IReadOnlyList<string>? ArgumentPrefix = null, TimeSpan? RequestTimeout = null)
{
    public string? LocalModel { get; init; }
    public string? IsolatedHome { get; init; }
}

public sealed class CodexRuntime(CodexRuntimeOptions options) : IAgentRuntime
{
    public RuntimeKind Kind => RuntimeKind.CodexAppServer;
    public async Task<RuntimeProbe> ProbeAsync(CancellationToken ct)
    {
        try
        {
            await using var rpc = new CodexConnection(options);
            var result = await rpc.Request("initialize", Initialize, ct);
            return new(true, result.TryGetProperty("userAgent", out var v) ? v.GetString() : null);
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or TimeoutException) { return new(false); }
    }
    internal static object Initialize => new { clientInfo = new { name = "rolecrew", title = "RoleCrew AI", version = "0.1.0" } };
    public async Task<IAgentSession> StartSessionAsync(SessionStart start, CancellationToken ct)
    {
        var rpc = new CodexConnection(options);
        try
        {
            await rpc.Request("initialize", Initialize, ct);
            await rpc.Write(new { method = "initialized", @params = new { } }, ct);
            var config = new Dictionary<string, object>();
            if (start.Mcp is { } mcp)
                config["mcp_servers"] = new Dictionary<string, object> { [mcp.Name] = new { command = mcp.Command, args = mcp.Args, env = mcp.Env } };
            if (options.LocalModel != null)
            {
                config["model_providers"] = new Dictionary<string, object> { ["rolecrew-local"] = new {
                    name = "Local Ollama", base_url = "http://localhost:11434/v1", wire_api = "responses",
                    requires_openai_auth = false, supports_websockets = false
                } };
                config["web_search"] = "disabled";
                config["features"] = new { apps = false, plugins = false, shell_tool = false, unified_exec = false, multi_agent = false };
            }
            var result = await rpc.Request("thread/start", new { cwd = Path.GetFullPath(options.WorkingDirectory),
                sandbox = "read-only", approvalPolicy = "untrusted", approvalsReviewer = "user", ephemeral = true,
                model = options.LocalModel, modelProvider = options.LocalModel == null ? null : "rolecrew-local",
                config = config.Count == 0 ? null : config }, ct);
            return new CodexSession(rpc, result.GetProperty("thread").GetProperty("id").GetString()!);
        }
        catch { await rpc.DisposeAsync(); throw; }
    }
}

internal sealed class CodexConnection : IAsyncDisposable
{
    private readonly Process process;
    private readonly SemaphoreSlim writer = new(1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> pending = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly Task reader;
    private readonly Task stderr;
    private readonly TimeSpan timeout;
    private int nextId;
    private readonly object closeGate = new();
    private Task? closing;
    public Channel<JsonElement> Messages { get; } = Channel.CreateBounded<JsonElement>(new BoundedChannelOptions(1024) { SingleReader = true, SingleWriter = true });
    public CodexConnection(CodexRuntimeOptions options)
    {
        timeout = options.RequestTimeout ?? TimeSpan.FromSeconds(30);
        var info = new ProcessStartInfo(options.Executable) { WorkingDirectory = Path.GetFullPath(options.WorkingDirectory),
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false) };
        foreach (var arg in options.ArgumentPrefix ?? ["app-server", "--listen", "stdio://"]) info.ArgumentList.Add(arg);
        if (options.IsolatedHome != null)
        {
            // A local crew uses its own MCP configuration and no inherited provider credentials.
            info.Environment.Clear();
            foreach (var key in new[] { "SystemRoot", "SystemDrive", "TEMP", "TMP", "PATH", "PATHEXT", "USERPROFILE", "LOCALAPPDATA", "APPDATA" })
                if (Environment.GetEnvironmentVariable(key) is { } value) info.Environment[key] = value;
            info.Environment["CODEX_HOME"] = options.IsolatedHome;
        }
        process = Process.Start(info) ?? throw new IOException("Could not start Codex.");
        stderr = DrainErrors();
        reader = Read();
    }
    private async Task DrainErrors()
    {
        var buffer = new char[4096];
        try { while (await process.StandardError.ReadAsync(buffer, lifetime.Token) > 0) { } }
        catch (OperationCanceledException) { }
    }
    private async Task Read()
    {
        Exception failure = new IOException("Codex exited.");
        try
        {
            while (await process.StandardOutput.ReadLineAsync(lifetime.Token) is { } line)
            {
                if (line.Length > 4 * 1024 * 1024) throw new JsonException("Codex frame exceeds the supported size.");
                var message = JsonSerializer.Deserialize<JsonElement>(line);
                if (!message.TryGetProperty("method", out _) && message.TryGetProperty("id", out var id) && id.TryGetInt32(out var n) && pending.TryRemove(n, out var completion))
                {
                    if (message.TryGetProperty("error", out _)) completion.TrySetException(new IOException("Codex rejected the request."));
                    else completion.TrySetResult(message.GetProperty("result").Clone());
                }
                else if (!Messages.Writer.TryWrite(message)) throw new JsonException("Codex notification buffer exceeded.");
            }
        }
        catch (Exception e) { failure = e; }
        finally
        {
            foreach (var completion in pending.Values) completion.TrySetException(failure);
            Messages.Writer.TryComplete(failure);
        }
    }
    public async Task Write(object message, CancellationToken ct)
    {
        await writer.WaitAsync(ct);
        try { await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), ct); await process.StandardInput.FlushAsync(ct); }
        finally { writer.Release(); }
    }
    public async Task<JsonElement> Request(string method, object parameters, CancellationToken ct)
    {
        var id = Interlocked.Increment(ref nextId);
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = completion;
        try { await Write(new { id, method, @params = parameters }, ct); return await completion.Task.WaitAsync(timeout, ct); }
        finally { pending.TryRemove(id, out _); }
    }
    public ValueTask DisposeAsync()
    {
        lock (closeGate) return new(closing ??= Close());
    }
    private async Task Close()
    {
        lifetime.Cancel();
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        await process.WaitForExitAsync();
        await Task.WhenAll(reader, stderr);
        process.Dispose(); lifetime.Dispose(); writer.Dispose();
    }
}

internal sealed class CodexSession(CodexConnection rpc, string threadId) : IAgentSession
{
    private readonly object gate = new();
    private readonly Dictionary<string, JsonElement> approvals = new();
    private CancellationTokenSource? active;
    private string? turnId;
    private bool disposed;
    private bool unusable;
    private volatile bool denied;
    private long? priorInputTokens = 0;
    private long? priorOutputTokens = 0;

    public async IAsyncEnumerable<RuntimeEvent> SendAsync(TurnInput input, [EnumeratorCancellation] CancellationToken ct)
    {
        CancellationTokenSource cancellation;
        lock (gate)
        {
            if (disposed || unusable || active != null) throw new InvalidOperationException("Session unavailable or turn already active.");
            active = cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct); denied = false;
        }
        var output = Channel.CreateUnbounded<RuntimeEvent>();
        var run = Run(input, output.Writer, cancellation.Token);
        try
        {
            await foreach (var e in output.Reader.ReadAllAsync())
            {
                if (e is ToolCallCompleted { Result: { } receipt } command &&
                    receipt.GetProperty("type").GetString() == "commandExecution" &&
                    receipt.TryGetProperty("aggregatedOutput", out var text) && text.ValueKind == JsonValueKind.String)
                    yield return command with { TerminalText = text.GetString() };
                else yield return e;
            }
        }
        finally
        {
            cancellation.Cancel(); await run;
            lock (gate) { active = null; turnId = null; approvals.Clear(); }
            cancellation.Dispose();
        }
    }
    private async Task Run(TurnInput input, ChannelWriter<RuntimeEvent> output, CancellationToken ct)
    {
        var reason = StopReason.Failed; string? error = null;
        Usage usage = new(null, null, null, null);
        long? totalInputTokens = null, totalOutputTokens = null;
        var items = new Dictionary<string, JsonElement>();
        try
        {
            var start = await rpc.Request("turn/start", new { threadId, input = new[] { new { type = "text", text = input.Text, text_elements = Array.Empty<object>() } } }, ct);
            turnId = start.GetProperty("turn").GetProperty("id").GetString();
            await foreach (var m in rpc.Messages.Reader.ReadAllAsync(ct))
            {
                var method = m.GetProperty("method").GetString();
                var p = m.GetProperty("params");
                if (p.TryGetProperty("threadId", out var tid) && tid.GetString() != threadId) continue;
                if (p.TryGetProperty("turnId", out var turn) && turn.GetString() != turnId) continue;
                if (m.TryGetProperty("id", out var requestId))
                {
                    if (method is not ("item/commandExecution/requestApproval" or "item/fileChange/requestApproval"))
                    {
                        await rpc.Write(new { id = requestId, error = new { code = -32601, message = "Unsupported request" } }, ct);
                        throw new JsonException("Unsupported server request.");
                    }
                    var key = requestId.GetRawText();
                    lock (gate) { if (!approvals.TryAdd(key, requestId.Clone())) throw new JsonException("Duplicate approval."); }
                    var file = method == "item/fileChange/requestApproval";
                    var paths = new List<string>();
                    var itemId = file ? p.GetProperty("itemId").GetString()! : null;
                    if (itemId != null && items.TryGetValue(itemId, out var item) && item.TryGetProperty("changes", out var changes))
                        paths.AddRange(changes.EnumerateArray().Select(c => c.GetProperty("path").GetString()!));
                    // A file-change approval names the fileChange item whose patch CodexPatch records under the same id.
                    output.TryWrite(new PermissionRequested(key, file ? PermissionKind.Write : PermissionKind.Command, p.GetRawText(), paths)
                        { ProposalId = itemId });
                    continue;
                }
                switch (method)
                {
                    case "serverRequest/resolved":
                        lock (gate) approvals.Remove(p.GetProperty("requestId").GetRawText());
                        break;
                    case "item/agentMessage/delta": output.TryWrite(new TextDelta(p.GetProperty("itemId").GetString()!, p.GetProperty("delta").GetString()!)); break;
                    case "item/started":
                    case "item/completed":
                        var item = p.GetProperty("item");
                        var type = item.GetProperty("type").GetString();
                        var id = item.GetProperty("id").GetString()!;
                        if (type is "commandExecution" or "fileChange" or "mcpToolCall")
                        {
                            if (method == "item/started")
                            {
                                if (!items.TryAdd(id, item.Clone())) throw new JsonException("Duplicate item.");
                                output.TryWrite(new ToolCallStarted(id, type, item.Clone()));
                                if (type == "fileChange" && item.TryGetProperty("changes", out var proposals))
                                    foreach (var change in CodexPatch.Read(proposals, id, "proposed")) output.TryWrite(change);
                            }
                            else
                            {
                                if (!items.Remove(id, out var original)) throw new JsonException("Unknown item completion.");
                                var status = item.GetProperty("status").GetString();
                                var ok = status == "completed";
                                output.TryWrite(new ToolCallCompleted(id, ok, item.Clone()));
                                if (type == "fileChange" && (item.TryGetProperty("changes", out var files) || original.TryGetProperty("changes", out files)))
                                    foreach (var change in CodexPatch.Read(files, id, ok ? "applied" : status == "declined" ? "rejected" : "failed"))
                                        output.TryWrite(change);
                            }
                        }
                        break;
                    case "thread/tokenUsage/updated":
                        // `last` is one model call; `total` includes every call in this thread.
                        var info = p.GetProperty("tokenUsage");
                        var tokens = info.TryGetProperty("total", out var total) ? total : default;
                        totalInputTokens = TokenCount(tokens, "inputTokens");
                        totalOutputTokens = TokenCount(tokens, "outputTokens");
                        usage = new(TokenDelta(totalInputTokens, priorInputTokens), TokenDelta(totalOutputTokens, priorOutputTokens), null, null);
                        break;
                    case "turn/completed":
                        var ended = p.GetProperty("turn");
                        if (ended.GetProperty("id").GetString() != turnId) break;
                        reason = denied ? StopReason.Denied : ended.GetProperty("status").GetString() switch
                        { "completed" => StopReason.Completed, "interrupted" => StopReason.Cancelled, _ => StopReason.Failed };
                        if (reason == StopReason.Completed && items.Count != 0) throw new JsonException("Unfinished items.");
                        if (reason == StopReason.Failed) error = ended.TryGetProperty("error", out var failure) && failure.ValueKind == JsonValueKind.Object &&
                            failure.TryGetProperty("codexErrorInfo", out var code) && code.ValueKind == JsonValueKind.String &&
                            code.GetString() is "rateLimitExceeded" or "usageLimitExceeded" ? "provider.rate_limited" : "provider.unreachable";
                        return;
                }
            }
            error = "provider.unreachable";
        }
        catch (OperationCanceledException) { reason = StopReason.Cancelled; }
        catch (Exception e) { reason = StopReason.Failed; error = e is JsonException or KeyNotFoundException or InvalidOperationException ? "runtime.protocol" : "provider.unreachable"; }
        finally
        {
            // A missing final total makes the next turn's baseline unknown, not zero.
            priorInputTokens = totalInputTokens;
            priorOutputTokens = totalOutputTokens;
            lock (gate) approvals.Clear();
            if (reason == StopReason.Cancelled && turnId != null)
            {
                try { using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2)); await rpc.Request("turn/interrupt", new { threadId, turnId }, timeout.Token); } catch { }
            }
            try
            {
                if (reason is StopReason.Cancelled or StopReason.Failed)
                {
                    lock (gate) unusable = true;
                    await rpc.DisposeAsync();
                }
            }
            finally { output.TryWrite(usage); output.TryWrite(new TurnEnded(reason, error)); output.TryComplete(); }
        }
    }
    private static long? TokenCount(JsonElement total, string name) =>
        total.ValueKind == JsonValueKind.Object && total.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var count) && count >= 0 ? count : null;

    private static int? TokenDelta(long? total, long? baseline) =>
        total is { } current && baseline is { } prior && current >= prior && current - prior <= int.MaxValue
            ? (int)(current - prior) : null;

    public async Task RespondAsync(string requestId, ApprovalDecision decision, CancellationToken ct)
    {
        JsonElement id;
        lock (gate)
        {
            if (disposed || active == null || active.IsCancellationRequested || !approvals.Remove(requestId, out id)) throw new InvalidOperationException("No pending approval.");
            if (decision == ApprovalDecision.Reject) denied = true;
        }
        try { await rpc.Write(new { id, result = new { decision = decision == ApprovalDecision.Approve ? "accept" : "decline" } }, ct); }
        catch { lock (gate) active?.Cancel(); throw; }
    }
    public Task CancelAsync(CancellationToken ct) { ct.ThrowIfCancellationRequested(); lock (gate) active?.Cancel(); return Task.CompletedTask; }
    public async ValueTask DisposeAsync()
    {
        lock (gate) { if (disposed) return; disposed = true; active?.Cancel(); approvals.Clear(); }
        await rpc.DisposeAsync();
    }
}
