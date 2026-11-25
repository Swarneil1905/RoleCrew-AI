using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LocalMind.AgentHub.Core;

public sealed record RunRecord(string Runtime, string Session, IReadOnlyList<string> Tools, string Outcome, string Detail, string Revision, IReadOnlyList<string> Files, double? CostUsd, string Identity = "")
{ public bool IsFixture => Identity.Contains("fixture", StringComparison.OrdinalIgnoreCase); }
public sealed record McpTool(string Name, string Description, string InputSchema);
public sealed record SkillEntry(string Runtime, string Kind, string Name, string Origin, string Version, string Permissions, string Path)
{ public string Id => $"{Runtime}:{Kind}:{Name}"; }

/// <summary>The smallest Model Context Protocol client that works over a child process: newline-delimited JSON-RPC on stdio.</summary>
public sealed class McpClient : IAsyncDisposable
{
    private readonly Process p;
    private int id;
    public int CallsSent { get; private set; }
    private McpClient(Process p) => this.p = p;

    public static async Task<McpClient> Start(string exe, IEnumerable<string> args, string? cwd = null, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(exe) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = new UTF8Encoding(false) };
        if (cwd != null) psi.WorkingDirectory = cwd;
        foreach (var a in args) psi.ArgumentList.Add(a);
        var c = new McpClient(Process.Start(psi)!);
        _ = c.p.StandardError.ReadToEndAsync();
        await c.Rpc("initialize", new { protocolVersion = "2024-11-05", capabilities = new { }, clientInfo = new { name = "agent-hub", version = "1" } }, ct);
        await c.p.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
        await c.p.StandardInput.FlushAsync(ct);
        return c;
    }

    private async Task<JsonElement> Rpc(string method, object args, CancellationToken ct)
    {
        int n = ++id;
        await p.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = n, method, @params = args }));
        await p.StandardInput.FlushAsync(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(20));
        while (true)
        {
            string? line = await p.StandardOutput.ReadLineAsync(timeout.Token) ?? throw new IOException("The tool server closed its output.");
            using var doc = JsonDocument.Parse(line);
            if (!doc.RootElement.TryGetProperty("id", out var rid) || rid.GetInt32() != n) continue;
            if (doc.RootElement.TryGetProperty("error", out var er)) throw new InvalidOperationException(er.GetRawText());
            return doc.RootElement.GetProperty("result").Clone();
        }
    }

    public async Task<IReadOnlyList<McpTool>> ListTools(CancellationToken ct = default)
    {
        var r = await Rpc("tools/list", new { }, ct);
        return r.GetProperty("tools").EnumerateArray().Select(t => new McpTool(t.GetProperty("name").GetString()!, t.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "", t.TryGetProperty("inputSchema", out var s) ? s.GetRawText() : "{}")).ToList();
    }

    public async Task<string> Call(string tool, string argsJson, CancellationToken ct = default)
    {
        CallsSent++;
        using var a = JsonDocument.Parse(argsJson);
        var r = await Rpc("tools/call", new { name = tool, arguments = a.RootElement }, ct);
        return string.Concat(r.GetProperty("content").EnumerateArray().Select(c => c.TryGetProperty("text", out var t) ? t.GetString() : ""));
    }

    public ValueTask DisposeAsync() { try { p.StandardInput.Close(); if (!p.WaitForExit(2000)) p.Kill(true); } catch (InvalidOperationException) { } p.Dispose(); return ValueTask.CompletedTask; }
}

/// <summary>What each runtime has installed, read from its own folder. Separate per runtime; the origin and permissions are what the files declare.</summary>
public static class Inventory
{
    public static IReadOnlyList<SkillEntry> Scan(string runtime, string home)
    {
        List<SkillEntry> list = [];
        if (!Directory.Exists(home)) return list;
        foreach (var f in Safe(home, "plugin.json"))
        {
            string dir = Path.GetDirectoryName(f)!;
            if (Path.GetFileName(dir) is not (".claude-plugin" or ".codex-plugin")) continue;
            string root = Path.GetDirectoryName(dir)!;
            try
            {
                using var d = JsonDocument.Parse(File.ReadAllText(f)); var e = d.RootElement;
                string name = e.TryGetProperty("name", out var n) ? n.GetString() ?? "" : Path.GetFileName(root);
                string version = e.TryGetProperty("version", out var v) ? v.GetString() ?? "" : Path.GetFileName(root);
                var rel = Path.GetRelativePath(home, root).Split(Path.DirectorySeparatorChar);
                string origin = rel.Length >= 3 && rel[^3..^2].Length == 1 && rel.Contains("cache") ? rel[Array.IndexOf(rel, "cache") + 1] : "local: " + Path.GetRelativePath(home, root);
                List<string> perms = [];
                if (File.Exists(Path.Combine(root, "hooks", "hooks.json")) || Directory.Exists(Path.Combine(root, "hooks"))) perms.Add("hooks");
                if (File.Exists(Path.Combine(root, ".mcp.json"))) perms.Add("mcp servers");
                if (Directory.Exists(Path.Combine(root, "agents"))) perms.Add("agents");
                list.Add(new(runtime, "plugin", name, origin, version, perms.Count == 0 ? "none declared" : string.Join(", ", perms), root));
            }
            catch (Exception ex) when (ex is JsonException or IOException) { }
        }
        foreach (var f in Safe(home, "SKILL.md"))
        {
            string text; try { text = File.ReadAllText(f); } catch (IOException) { continue; }
            var fm = Regex.Match(text, @"\A---\r?\n(?<y>.*?)\r?\n---", RegexOptions.Singleline);
            string Field(string k) { var m = Regex.Match(fm.Groups["y"].Value, $@"^{k}:\s*(?<v>.+)$", RegexOptions.Multiline); return m.Success ? m.Groups["v"].Value.Trim().Trim('"') : ""; }
            string name = Field("name"); if (name == "") name = Path.GetFileName(Path.GetDirectoryName(f)!);
            string tools = Field("allowed-tools");
            var rel = Path.GetRelativePath(home, f).Split(Path.DirectorySeparatorChar);
            list.Add(new(runtime, "skill", name, rel.Length > 2 && rel[0] == "plugins" ? "plugin: " + string.Join("/", rel.Take(rel.Length - 3)) : "local: " + string.Join("/", rel.Take(rel.Length - 1)), Field("version"), tools == "" ? "inherits the runtime's permissions" : "allowed-tools: " + tools, f));
        }
        return list.GroupBy(e => e.Id + "|" + e.Origin).Select(g => g.First()).ToList();
    }

    private static IEnumerable<string> Safe(string home, string pattern)
    {
        try { return Directory.EnumerateFiles(home, pattern, new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 10 }).ToList(); }
        catch (IOException) { return []; }
    }
}

/// <summary>
/// The local control channel: a named pipe that only the current user can open, with a shared token, a request size cap, a nonce that makes a repeated
/// privileged command return its first answer instead of running again, a rate limit on privileged commands and a bounded queue.
/// </summary>
public sealed class ControlChannel : IAsyncDisposable
{
    private readonly string pipe, token;
    private readonly Func<string, string, string> handler;
    private readonly HashSet<string> privileged;
    private readonly int maxBytes, queueLimit, rateLimit;
    private readonly TimeSpan window;
    private readonly Func<DateTimeOffset> now;
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim serial = new(1);
    private readonly Dictionary<string, string> seen = [];
    private readonly Queue<DateTimeOffset> stamps = new();
    private readonly object gate = new();
    private int pending;
    private Task? loop;
    public Dictionary<string, int> Counts { get; } = [];
    public int Executed { get; private set; }

    public ControlChannel(string pipe, string token, Func<string, string, string> handler, IEnumerable<string> privilegedCommands, int maxRequestBytes = 2048, int queueLimit = 4, int privilegedPerWindow = 3, TimeSpan? window = null, Func<DateTimeOffset>? clock = null)
    {
        (this.pipe, this.token, this.handler, maxBytes, this.queueLimit, rateLimit) = (pipe, token, handler, maxRequestBytes, queueLimit, privilegedPerWindow);
        privileged = new(privilegedCommands); this.window = window ?? TimeSpan.FromMinutes(1); now = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public void Start() => loop = Task.Run(async () =>
    {
        while (!stop.IsCancellationRequested)
        {
            var s = new NamedPipeServerStream(pipe, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try { await s.WaitForConnectionAsync(stop.Token); } catch (OperationCanceledException) { s.Dispose(); return; }
            _ = Task.Run(() => Handle(s));
        }
    });

    private void Count(string k) { lock (gate) Counts[k] = Counts.GetValueOrDefault(k) + 1; }

    private async Task Handle(NamedPipeServerStream s)
    {
        try
        {
            using (s)
            {
                var buf = new List<byte>(); var one = new byte[1]; bool tooBig = false;
                int drained = 0; // an oversize line is read and dropped (up to 1 MB) so the sender is not left blocked on a full pipe
                while (await s.ReadAsync(one, stop.Token) == 1 && one[0] != '\n')
                {
                    if (tooBig) { if (++drained > 1 << 20) break; continue; }
                    if (buf.Count >= maxBytes) { tooBig = true; continue; }
                    buf.Add(one[0]);
                }
                string reply = tooBig ? Reject("too_large") : Process(Encoding.UTF8.GetString([.. buf]));
                await s.WriteAsync(Encoding.UTF8.GetBytes(reply + "\n"), stop.Token); await s.FlushAsync(stop.Token);
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { Count("dropped"); }
    }

    private string Reject(string why) { Count(why); return "error " + why; }

    private string Process(string line)
    {
        var parts = line.Split(' ', 4);
        if (parts.Length < 3) return Reject("malformed");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(parts[0])), SHA256.HashData(Encoding.UTF8.GetBytes(token)))) return Reject("unauthorized");
        string nonce = parts[1], command = parts[2], args = parts.Length > 3 ? parts[3] : "";
        bool priv = privileged.Contains(command);
        lock (gate)
        {
            if (priv && seen.TryGetValue(nonce, out var first)) { Count("replayed"); return "ok " + first; }
            if (priv)
            {
                while (stamps.Count > 0 && now() - stamps.Peek() > window) stamps.Dequeue();
                if (stamps.Count >= rateLimit) { Count("rate_limited"); return "error rate_limited"; }
            }
            if (pending >= queueLimit) { Count("busy"); return "error busy"; }
            pending++;
            if (priv) stamps.Enqueue(now());
        }
        try
        {
            serial.Wait(stop.Token);
            try { string r = handler(command, args); Executed++; if (priv) lock (gate) seen[nonce] = r; Count("executed"); return "ok " + r; }
            finally { serial.Release(); }
        }
        finally { lock (gate) pending--; }
    }

    public static async Task<string> Send(string pipe, string line, CancellationToken ct = default)
    {
        await using var c = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await c.ConnectAsync(5000, ct);
        await c.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), ct); await c.FlushAsync(ct);
        var buf = new List<byte>(); var one = new byte[1];
        while (await c.ReadAsync(one, ct) == 1 && one[0] != '\n') buf.Add(one[0]);
        return Encoding.UTF8.GetString([.. buf]);
    }

    public async ValueTask DisposeAsync() { stop.Cancel(); if (loop != null) try { await loop; } catch (OperationCanceledException) { } }
}

public sealed record MatrixRow(string Runtime, string Platform, string Login, string DataSent, string Streaming, string Tools, string Cancellation, string Charging, string Status);

public static class CapabilityMatrix
{
    public static IReadOnlyList<MatrixRow> Rows(RuntimeInfo claude, RuntimeInfo codex, SandboxStatus sandbox)
    {
        string osNow = OperatingSystem.IsWindows() ? "Windows" : Environment.OSVersion.Platform.ToString();
        string Report(RuntimeInfo r) => $"discovery: {(r.Found ? (r.Identified ? "found, " + r.Version : "found, not identified") : "not found")}; sign-in: {r.SignIn}; isolated dispatch: {r.DispatchState}";
        List<MatrixRow> rows =
        [
            new("Claude Code", osNow,
                claude.Found ? (claude.SignedIn ? claude.SignInDetail : "not signed in inside the isolated profile; the owner's own sign-in is not used") : "not available",
                "the task prompt and the files Claude reads in the task workspace go to Anthropic; nothing else is passed",
                claude.Capabilities.Contains("streamed events") ? "yes: stream-json events (session, tool use, result)" : "not detected",
                "Read, Write, Edit only; Bash, web tools and user MCP servers off; plugins only from the project's enabled list",
                "owner stop ends the whole process tree; recorded as cancelled",
                claude.Found ? claude.Billing : "n/a", Report(claude)),
            new("Codex", osNow,
                codex.Found ? (codex.SignedIn ? codex.SignInDetail : "not signed in inside the isolated profile; the owner's own sign-in is not used") : "not available",
                "the task prompt and files read in the task workspace go to the account provider; nothing else is passed",
                codex.Capabilities.Contains("streamed events") ? "yes: --json events (thread, turn, item)" : "not detected",
                "workspace-write sandbox, ephemeral session, no user config",
                "owner stop ends the whole process tree; recorded as cancelled",
                codex.Found ? codex.Billing : "n/a", Report(codex)),
            new("Fixture runtime (scripted)", osNow, "none", "nothing leaves the machine", "yes: JSON lines", "whatever the fixture does, inside the boundary", "process tree kill", "no charge", sandbox.Enforced ? "scripted checks only; isolated by " + sandbox.Boundary : "isolation off: " + sandbox.Detail),
        ];
        foreach (var os in new[] { "macOS", "Linux" })
            foreach (var r in new[] { "Claude Code", "Codex" })
                rows.Add(new(r, os, "not tested", "same as above", "not tested", "not tested", "not tested", "same as above", $"unavailable: no {os} machine; the worker isolation boundary is also not driven there"));
        return rows;
    }
}
