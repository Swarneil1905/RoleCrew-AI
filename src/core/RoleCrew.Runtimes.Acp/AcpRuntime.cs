using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using RoleCrew.Domain;

namespace RoleCrew.Runtimes.Acp;

public sealed record AcpLaunch(string Executable, IReadOnlyList<string> Arguments, string WorkingDirectory)
{
    public static AcpLaunch FromPackage(string node, string packageDirectory, string cwd, bool gemini)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(packageDirectory, "package.json")));
        var name = gemini ? "@google/gemini-cli" : "@agentclientprotocol/claude-agent-acp";
        var version = gemini ? "0.71.1" : "0.93.0";
        if (manifest.RootElement.GetProperty("name").GetString() != name || manifest.RootElement.GetProperty("version").GetString() != version)
            throw new InvalidOperationException("Install the pinned ACP package version: " + name + "@" + version);
        var entry = Path.GetFullPath(Path.Combine(packageDirectory, gemini ? "bundle/gemini.js" : "dist/index.js"));
        return new(node, gemini ? [entry, "--acp", "--approval-mode", "default"] : [entry], cwd);
    }
}

/// <summary>ACP v1 over supervised, newline-delimited JSON-RPC. No client filesystem or terminal capabilities.</summary>
public sealed class AcpRuntime(AcpLaunch launch) : IAgentRuntime
{
    // Mutations ask as writes. Anything not known to be read-only (fetch, other, unknown) asks as a command.
    public static PermissionKind PermissionKindFor(string? acpKind) => acpKind switch
    {
        "edit" or "delete" or "move" => PermissionKind.Write,
        "read" or "search" or "think" => PermissionKind.EveryStep,
        _ => PermissionKind.Command,
    };

    public RuntimeKind Kind => RuntimeKind.Acp;
    public async Task<RuntimeProbe> ProbeAsync(CancellationToken ct)
    {
        try { await using var session = await Session.Open(launch, false, ct); return new(true, "ACP/1"); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is IOException or InvalidOperationException or JsonException or System.ComponentModel.Win32Exception or OperationCanceledException) { return new(false); }
    }
    public async Task<IAgentSession> StartSessionAsync(SessionStart start, CancellationToken ct) => await Session.Open(launch, true, ct, start.Mcp);

    private sealed class Session : IAgentSession
    {
        private readonly Process process;
        private readonly ProcessJob? job;
        private readonly Task stderr;
        private readonly SemaphoreSlim writes = new(1);
        private readonly object gate = new();
        private CancellationTokenSource? turn;
        private TaskCompletionSource<ApprovalDecision>? permission;
        private string? permissionId;
        private string sessionId = "";
        private int sequence;
        private bool disposed;
        private bool unusable;
        private Task? pump;

        private Session(AcpLaunch launch)
        {
            if (!Path.IsPathFullyQualified(launch.WorkingDirectory) || !Directory.Exists(launch.WorkingDirectory))
                throw new ArgumentException("ACP requires an existing absolute working directory.");
            var info = new ProcessStartInfo(launch.Executable) { WorkingDirectory = launch.WorkingDirectory, UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8 };
            foreach (var arg in launch.Arguments) info.ArgumentList.Add(arg);
            process = Process.Start(info) ?? throw new IOException("ACP process could not start.");
            try { if (OperatingSystem.IsWindows()) job = new ProcessJob(process); }
            catch { process.Kill(entireProcessTree: true); process.Dispose(); throw; }
            stderr = DrainErrors();
        }
        private async Task DrainErrors()
        {
            var buffer = new char[4096];
            try { while (await process.StandardError.ReadAsync(buffer) != 0) { } }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        }
        // ACP stdio MCP servers: environment is a list of name/value pairs.
        private static object[] McpServers(McpServerSpec? mcp) => mcp == null ? [] :
            [new { name = mcp.Name, command = mcp.Command, args = mcp.Args, env = mcp.Env.Select(x => new { name = x.Key, value = x.Value }).ToArray() }];
        internal static async Task<Session> Open(AcpLaunch launch, bool createSession, CancellationToken ct, McpServerSpec? mcp = null)
        {
            var self = new Session(launch);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                var initialized = await self.Request("initialize", new { protocolVersion = 1, clientCapabilities = new { }, clientInfo = new { name = "RoleCrew", version = "1" } }, deadline.Token);
                if (initialized.GetProperty("protocolVersion").GetInt32() != 1) throw new InvalidOperationException("Unsupported ACP version.");
                if (createSession)
                {
                    var created = await self.Request("session/new", new { cwd = launch.WorkingDirectory, mcpServers = McpServers(mcp) }, deadline.Token);
                    self.sessionId = created.GetProperty("sessionId").GetString() ?? throw new JsonException();
                    if (string.IsNullOrEmpty(self.sessionId)) throw new JsonException();
                    // Explicit default mode prevents inherited permissive adapter settings.
                    if (created.TryGetProperty("modes", out var modes) && modes.GetProperty("currentModeId").GetString() != "default")
                        await self.Request("session/set_mode", new { sessionId = self.sessionId, modeId = "default" }, deadline.Token);
                }
                return self;
            }
            catch { await self.DisposeAsync(); throw; }
        }
        private async Task Send(object message, CancellationToken ct)
        {
            await writes.WaitAsync(ct);
            try { await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), ct); await process.StandardInput.FlushAsync(ct); }
            finally { writes.Release(); }
        }
        private async Task<JsonElement> Read(CancellationToken ct)
        {
            var line = new StringBuilder();
            var one = new char[1];
            while (true)
            {
                if (await process.StandardOutput.ReadAsync(one.AsMemory(), ct) == 0) throw new IOException("ACP process exited.");
                if (one[0] == '\n') break;
                if (line.Length >= 1024 * 1024) throw new JsonException("ACP frame too large.");
                line.Append(one[0]);
            }
            using var json = JsonDocument.Parse(line.ToString());
            if (json.RootElement.GetProperty("jsonrpc").GetString() != "2.0") throw new JsonException();
            return json.RootElement.Clone();
        }
        private async Task<JsonElement> Request(string method, object parameters, CancellationToken ct)
        {
            var id = ++sequence;
            await Send(new { jsonrpc = "2.0", id, method, @params = parameters }, ct);
            while (true)
            {
                var message = await Read(ct);
                if (message.TryGetProperty("method", out _)) { await Unsupported(message, ct); continue; }
                if (message.GetProperty("id").GetInt32() != id) throw new JsonException();
                if (message.TryGetProperty("error", out _)) throw new InvalidOperationException("ACP request failed.");
                return message.GetProperty("result");
            }
        }
        private Task Unsupported(JsonElement message, CancellationToken ct) => message.TryGetProperty("id", out var id)
            ? Send(new { jsonrpc = "2.0", id, error = new { code = -32601, message = "Unsupported client method" } }, ct) : Task.CompletedTask;

        public async IAsyncEnumerable<RuntimeEvent> SendAsync(TurnInput input, [EnumeratorCancellation] CancellationToken ct)
        {
            CancellationTokenSource active;
            lock (gate)
            {
                if (disposed || unusable || turn != null) throw new InvalidOperationException("ACP session is unavailable or already has an active turn.");
                turn = active = CancellationTokenSource.CreateLinkedTokenSource(ct);
            }
            var events = Channel.CreateBounded<RuntimeEvent>(128);
            pump = Run(input, events.Writer, active.Token);
            try { await foreach (var item in events.Reader.ReadAllAsync()) yield return item; }
            finally
            {
                active.Cancel();
                // Drain if a consumer abandons enumeration while the bounded writer is waiting.
                while (await events.Reader.WaitToReadAsync()) while (events.Reader.TryRead(out _)) { }
                await pump;
                lock (gate) { turn = null; permission = null; permissionId = null; }
                active.Dispose();
            }
        }
        private async Task Run(TurnInput input, ChannelWriter<RuntimeEvent> events, CancellationToken ct)
        {
            var reason = StopReason.Completed;
            string? error = null;
            var tools = new Dictionary<string, ToolState>();
            var announced = new HashSet<string>();
            var started = new HashSet<string>();
            var finished = new HashSet<string>();
            bool denied = false;
            try
            {
                var id = ++sequence;
                await Send(new { jsonrpc = "2.0", id, method = "session/prompt", @params = new { sessionId, prompt = new[] { new { type = "text", text = input.Text } } } }, ct);
                while (true)
                {
                    var message = await Read(ct);
                    if (!message.TryGetProperty("method", out var method))
                    {
                        if (message.GetProperty("id").GetInt32() != id) throw new JsonException();
                        if (message.TryGetProperty("error", out _)) { reason = denied ? StopReason.Denied : StopReason.Failed; error = denied ? null : "runtime.remote"; break; }
                        var stop = message.GetProperty("result").GetProperty("stopReason").GetString();
                        reason = denied ? StopReason.Denied : stop == "cancelled" ? StopReason.Cancelled : stop is "end_turn" or "max_tokens" or "max_turn_requests" or "refusal" ? StopReason.Completed : throw new JsonException();
                        break;
                    }
                    if (method.GetString() is not ("session/update" or "session/request_permission")) { await Unsupported(message, ct); continue; }
                    var p = message.GetProperty("params");
                    if (p.GetProperty("sessionId").GetString() != sessionId) throw new JsonException();
                    if (method.GetString() == "session/request_permission")
                    {
                        var request = message.GetProperty("id");
                        var patch = p.GetProperty("toolCall");
                        var permissionToolId = patch.GetProperty("toolCallId").GetString() ?? throw new JsonException();
                        if (!tools.TryGetValue(permissionToolId, out var tool)) tools.Add(permissionToolId, tool = new ToolState());
                        tool.Apply(patch);
                        var option = p.GetProperty("options").EnumerateArray().FirstOrDefault(x => x.GetProperty("kind").GetString() == "allow_once");
                        ApprovalDecision decision = ApprovalDecision.Reject;
                        if (option.ValueKind != JsonValueKind.Undefined)
                        {
                            var pending = new TaskCompletionSource<ApprovalDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
                            var key = Guid.NewGuid().ToString("N");
                            lock (gate) { permission = pending; permissionId = key; }
                            var kind = PermissionKindFor(tool.Kind);
                            await events.WriteAsync(new PermissionRequested(key, kind, tool.Title, tool.Paths), ct);
                            try { decision = await pending.Task.WaitAsync(ct); }
                            finally { lock (gate) { permission = null; permissionId = null; } }
                        }
                        denied |= decision == ApprovalDecision.Reject;
                        object outcome = decision == ApprovalDecision.Approve ? new { outcome = "selected", optionId = option.GetProperty("optionId").GetString() } : new { outcome = "cancelled" };
                        await Send(new { jsonrpc = "2.0", id = request, result = new { outcome } }, ct);
                        continue;
                    }
                    var update = p.GetProperty("update");
                    switch (update.GetProperty("sessionUpdate").GetString())
                    {
                        case "agent_message_chunk":
                            var content = update.GetProperty("content");
                            if (content.GetProperty("type").GetString() == "text") await events.WriteAsync(new TextDelta(input.TurnId, content.GetProperty("text").GetString()!), ct);
                            break;
                        case "tool_call":
                        case "tool_call_update":
                            var toolId = update.GetProperty("toolCallId").GetString() ?? throw new JsonException();
                            if (update.GetProperty("sessionUpdate").GetString() == "tool_call")
                            {
                                if (!announced.Add(toolId)) throw new JsonException();
                                if (!tools.ContainsKey(toolId)) tools.Add(toolId, new ToolState());
                            }
                            if (!tools.TryGetValue(toolId, out var state) || finished.Contains(toolId)) throw new JsonException();
                            state.Apply(update);
                            var status = state.Status;
                            if (status is not ("pending" or "in_progress" or "completed" or "failed")) throw new JsonException();
                            if (status != "pending" && started.Add(toolId))
                                await events.WriteAsync(new ToolCallStarted(toolId, state.Title, state.Input ?? JsonSerializer.SerializeToElement(new { })), ct);
                            if (status is "completed" or "failed")
                            {
                                finished.Add(toolId);
                                await events.WriteAsync(new ToolCallCompleted(toolId, status == "completed", state.Output)
                                    { TerminalText = state.CommandOutput() }, ct);
                            }
                            break;
                    }
                }
            }
            catch (OperationCanceledException) { reason = StopReason.Cancelled; unusable = true; await NotifyCancel(); }
            catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
            { reason = StopReason.Failed; error = e is IOException ? "runtime.exited" : "runtime.protocol"; unusable = true; }
            finally
            {
                if (reason == StopReason.Completed && started.Except(finished).Any())
                { reason = StopReason.Failed; error = "runtime.protocol"; unusable = true; }
                if (unusable)
                {
                    try { await Stop(); }
                    catch (Exception e) when (e is TimeoutException or System.ComponentModel.Win32Exception) { reason = StopReason.Failed; error = "runtime.shutdown"; }
                }
                foreach (var tool in started.Except(finished)) await events.WriteAsync(new ToolCallCompleted(tool, false, null));
                await events.WriteAsync(new Usage(null, null, null, null));
                await events.WriteAsync(new TurnEnded(reason, error));
                events.TryComplete();
            }
        }
        private sealed class ToolState
        {
            internal string Title = "Agent operation";
            internal string? Kind;
            internal string Status = "pending";
            internal string[] Paths = [];
            internal JsonElement? Input, Output;

            internal string? CommandOutput()
            {
                if (Kind != "execute" || Output is not { } value) return null;
                if (value.ValueKind == JsonValueKind.String) return value.GetString();
                if (value.ValueKind != JsonValueKind.Object) return null;
                var lines = new List<string>();
                foreach (var key in new[] { "stdout", "stderr" })
                    if (value.TryGetProperty(key, out var line) && line.ValueKind == JsonValueKind.String)
                        lines.Add(line.GetString()!);
                return lines.Count > 0 ? string.Join("\n", lines) : null;
            }

            internal void Apply(JsonElement patch)
            {
                // ACP v1 nullable updates leave existing values unchanged; arrays replace collections.
                foreach (var field in patch.EnumerateObject())
                {
                    if (field.Value.ValueKind == JsonValueKind.Null) continue;
                    switch (field.Name)
                    {
                        case "title": Title = field.Value.GetString()!; break;
                        case "kind": Kind = field.Value.GetString(); break;
                        case "status": Status = field.Value.GetString()!; break;
                        case "locations": Paths = field.Value.EnumerateArray().Select(x => x.GetProperty("path").GetString()!).ToArray(); break;
                        case "rawInput": Input = field.Value; break;
                        case "rawOutput": Output = field.Value; break;
                    }
                }
            }
        }
        public Task RespondAsync(string requestId, ApprovalDecision decision, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (gate)
            {
                if (permissionId != requestId || permission == null || turn?.IsCancellationRequested != false || !permission.TrySetResult(decision))
                    throw new InvalidOperationException("Unknown or expired ACP permission request.");
                permission = null; permissionId = null;
            }
            return Task.CompletedTask;
        }
        public Task CancelAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (gate) { turn?.Cancel(); }
            return Task.CompletedTask;
        }
        private async Task NotifyCancel()
        {
            using var timeout = new CancellationTokenSource();
            timeout.CancelAfter(TimeSpan.FromSeconds(1));
            try { await Send(new { jsonrpc = "2.0", method = "session/cancel", @params = new { sessionId } }, timeout.Token); }
            catch (Exception e) when (e is IOException or InvalidOperationException or OperationCanceledException) { }
        }
        private async Task Stop()
        {
            job?.Dispose();
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)); }
            catch (InvalidOperationException) { }
        }
        public async ValueTask DisposeAsync()
        {
            lock (gate) { if (disposed) return; disposed = true; turn?.Cancel(); }
            await Stop();
            await stderr.WaitAsync(TimeSpan.FromSeconds(3));
            process.Dispose();
        }
    }
}
