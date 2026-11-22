using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LocalMind.AgentHub.Core;

/// <summary>What a runtime may use when it is launched for a project: the tools it is allowed, and the plugin folders the project has enabled. Everything else is switched off at launch.</summary>
public sealed record ToolPolicy(IReadOnlyList<string> AllowedTools, IReadOnlyList<string> PluginDirs)
{
    public static ToolPolicy Default { get; } = new(["Read", "Write", "Edit"], []);
}

/// <summary>Three separate facts: the executable was found and identified, the runtime is signed in inside its private profile, and the boundary is enforced. Dispatch needs all three.</summary>
public sealed record RuntimeInfo(string Name, string Executable, bool Found, bool Identified, string Version, IReadOnlyList<string> Capabilities, IReadOnlyList<string> MissingCapabilities, string SignIn, string SignInDetail, string Isolation, string Billing, string Detail)
{
    public bool Available => Found && Identified && MissingCapabilities.Count == 0;
    /// <summary>A scripted test program says so in its own version string; the window never presents it as the real runtime.</summary>
    public bool IsFixture => Version.Contains("fixture", StringComparison.OrdinalIgnoreCase);
    public bool SignedIn => SignIn == "signed in";
    public bool Dispatchable => Available && SignedIn && Isolation == "enforced";
    public string DispatchState => !Found ? "unavailable: executable not found" : Isolation != "enforced" ? "unavailable: " + Isolation : !Identified ? "unavailable: " + Detail : MissingCapabilities.Count > 0 ? "unavailable: missing " + string.Join(", ", MissingCapabilities) : !SignedIn ? "unavailable: not signed in inside the isolated profile" : "ready";
}

public sealed class RuntimeRefused(string code, string message) : InvalidOperationException(message) { public string Code { get; } = code; }

/// <summary>
/// A command-line coding runtime (Claude Code or Codex). Every launch, including the identity, capability and sign-in probes, runs inside the isolation boundary with a private profile folder,
/// never the owner's own profile. Completion needs the runtime's documented terminal event; the patch is read from git, not from what the runtime says it did.
/// </summary>
public sealed class CliRuntime
{
    private readonly string exe, profileRoot;
    private readonly string[] prefix;
    private readonly string[] extraRead;
    private RuntimeInfo? info;
    public string Name { get; }
    /// <summary>The arguments of the most recent dispatch, so the policy that applied can be shown and checked.</summary>
    public IReadOnlyList<string> LastArgs { get; private set; } = [];

    public CliRuntime(string name, string exe, string[] prefix, string profileRoot, IEnumerable<string>? readFolders = null)
    {
        (Name, this.exe, this.prefix, this.profileRoot) = (name, exe, prefix, Path.GetFullPath(profileRoot));
        extraRead = [.. readFolders ?? []];
    }

    /// <summary>Finds a command on PATH. A .cmd shim that launches an .exe is resolved to that exe; any other script is run through cmd.exe.</summary>
    public static (string Exe, string[] Prefix)? Resolve(string command)
    {
        if (Path.IsPathRooted(command) && File.Exists(command)) return FromFile(command);
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (Path.HasExtension(command) && File.Exists(Path.Combine(dir, command))) return FromFile(Path.Combine(dir, command));
                foreach (var ext in OperatingSystem.IsWindows() ? new[] { ".exe", ".cmd" } : new[] { "" })
                {
                    string f = Path.Combine(dir, command + ext);
                    if (File.Exists(f)) return FromFile(f);
                }
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    private static (string Exe, string[] Prefix) FromFile(string f)
    {
        if (!f.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)) return (f, []);
        var m = Regex.Match(File.ReadAllText(f), "\"%dp0%\\\\(?<p>[^\"]+?\\.exe)\"");
        string real = m.Success ? Path.Combine(Path.GetDirectoryName(f)!, m.Groups["p"].Value) : "";
        return File.Exists(real) ? (real, []) : (Path.Combine(Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows", "System32", "cmd.exe"), ["/c", f]);
    }

    /// <summary>
    /// Where this machine keeps Codex when it is installed with the desktop app and not on PATH. The app's folder cannot be listed by an ordinary process, so the package registration
    /// the owner's account already holds is read instead; the folder is listed only as a fallback.
    /// </summary>
    public static IEnumerable<string> KnownCodexLocations()
    {
        List<string> roots = [];
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
                foreach (var name in k?.GetSubKeyNames().Where(n => n.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase)) ?? [])
                    if (k!.OpenSubKey(name)?.GetValue("PackageRootFolder") is string root) roots.Add(root);
            }
            catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }
        }
        string apps = Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files", "WindowsApps");
        try { roots.AddRange(Directory.EnumerateDirectories(apps, "OpenAI.Codex_*")); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return roots.Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(d => d, StringComparer.Ordinal).Select(d => Path.Combine(d, "app", "resources", "codex.exe")).Where(File.Exists).ToList();
    }

    /// <summary>Explicit selection first, then PATH, then known install locations.</summary>
    public static (string Exe, string[] Prefix)? Locate(string name, string? chosen)
    {
        if (!string.IsNullOrWhiteSpace(chosen)) return File.Exists(chosen) ? FromFile(chosen) : null;
        if (Resolve(name) is { } r) return r;
        if (name == "codex" && KnownCodexLocations().FirstOrDefault() is { } k) return (k, []);
        return null;
    }

    private string Home => Path.Combine(profileRoot, Name, "home");

    private Sandbox.Running Launch(IEnumerable<string> args, string cwd, string? stdin, IEnumerable<string>? pluginRead = null)
    {
        foreach (var d in new[] { "tmp", ".claude", ".codex", Path.Combine("AppData", "Roaming"), Path.Combine("AppData", "Local") }) Directory.CreateDirectory(Path.Combine(Home, d));
        string? exeDir = Path.GetDirectoryName(exe);
        List<string> read = [.. extraRead, .. pluginRead ?? []]; if (exeDir != null) read.Add(exeDir);
        if (prefix.Length > 1 && File.Exists(prefix[1])) read.Add(Path.GetDirectoryName(prefix[1])!);
        // cmd.exe /c strips the first and last quote of a line that has more than two, so a script and a quoted argument need the whole command wrapped once more
        string? raw = prefix.Length == 2 && prefix[0] == "/c" ? $"{Sandbox.QuoteArg(exe)} /d /s /c \"{Sandbox.QuoteArg(prefix[1])}{string.Concat(args.Select(a => " " + Sandbox.QuoteArg(a)))}\"" : null;
        return Sandbox.Start(new(exe, [.. prefix, .. args], cwd, Sandbox.CleanEnv(Home), stdin, true, read, [Home, cwd], Path.Combine(profileRoot, Name, "logs"), raw));
    }

    private (int Exit, string Out) Quick(params string[] args)
    {
        using var run = Launch(args, Home, null);
        if (!run.Wait(TimeSpan.FromSeconds(45))) { run.Kill(); return (-1, "timed out"); }
        string o; try { o = File.ReadAllText(run.OutFile); } catch (IOException) { o = ""; }
        return (run.ExitCode, o + run.ReadErr());
    }

    private static readonly Dictionary<string, (string Flag, string Label)[]> Required = new()
    {
        ["claude"] = [("--print", "non-interactive run"), ("--output-format", "streamed events"), ("--allowedTools", "tool allowlist"), ("--permission-mode", "permission modes"), ("--strict-mcp-config", "no user MCP servers")],
        ["codex"] = [("--json", "streamed events"), ("--sandbox", "sandbox modes"), ("--ephemeral", "ephemeral sessions"), ("--cd", "working directory"), ("--ignore-user-config", "no user config")],
    };

    public RuntimeInfo Discover(bool refresh = false)
    {
        if (info != null && !refresh) return info;
        bool found = File.Exists(exe) || (prefix.Length > 1 && File.Exists(prefix[1]));
        var st = Sandbox.Status();
        string iso = st.Enforced ? "enforced" : "isolation boundary unavailable (" + st.Detail + ")";
        if (!found) return info = new(Name, exe, false, false, "", [], [], "unknown", "", iso, "n/a", "No executable at " + exe);
        if (!st.Enforced) return info = new(Name, exe, true, false, "", [], [], "unknown", "", iso, "n/a", "Not started: probing a runtime also needs the isolation boundary.");
        try
        {
            var v = Quick("--version");
            if (v.Exit != 0 || v.Out.Trim().Length == 0) return info = new(Name, exe, true, false, "", [], [], "unknown", "", iso, "n/a", "Started inside the boundary but --version failed: " + v.Out.Trim());
            string help = Quick(Name == "codex" ? ["exec", "--help"] : ["--help"]).Out;
            var req = Required.GetValueOrDefault(Name, []);
            var have = req.Where(r => help.Contains(r.Flag)).Select(r => r.Label).ToList();
            var miss = req.Where(r => !help.Contains(r.Flag)).Select(r => r.Flag).ToList();
            var s = Quick(Name == "codex" ? ["login", "status"] : ["auth", "status"]);
            (string signIn, string detail, string billing) = SignInOf(s);
            return info = new(Name, exe, true, true, v.Out.Trim().Split('\n')[0].Trim(), have, miss, signIn, detail, iso, billing, "");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        { return info = new(Name, exe, true, false, "", [], [], "unknown", "", iso, "n/a", "Could not start inside the boundary: " + e.Message); }
    }

    private (string SignIn, string Detail, string Billing) SignInOf((int Exit, string Out) s)
    {
        if (Name == "claude")
        {
            try
            {
                using var d = JsonDocument.Parse(s.Out.Trim().Length > 0 ? s.Out[s.Out.IndexOf('{')..] : "{}"); var r = d.RootElement;
                bool ok = r.TryGetProperty("loggedIn", out var l) && l.ValueKind == JsonValueKind.True;
                string method = r.TryGetProperty("authMethod", out var m) ? m.GetString() ?? "" : "", plan = r.TryGetProperty("subscriptionType", out var t) ? t.GetString() ?? "" : "";
                if (ok && method == "fixture") return ("signed in", "fixture sign-in (no real account)", "no one: a scripted fixture, no model is called");
                return ok ? ("signed in", "signed in inside the isolated profile via " + method, method == "claude.ai" ? $"the account that signed in to the isolated profile: its claude.ai {plan} plan usage" : $"the account behind '{method}'")
                          : ("not signed in", "The isolated profile has no sign-in; the owner's own profile is not used.", "whichever account signs in to the isolated profile");
            }
            catch (Exception e) when (e is JsonException or ArgumentOutOfRangeException) { return ("unknown", "status not readable: " + s.Out.Trim(), "unknown"); }
        }
        bool inn = s.Exit == 0 && s.Out.Contains("Logged in", StringComparison.OrdinalIgnoreCase) && !s.Out.Contains("Not logged", StringComparison.OrdinalIgnoreCase);
        return inn && s.Out.Contains("fixture", StringComparison.OrdinalIgnoreCase) ? ("signed in", "fixture sign-in (no real account)", "no one: a scripted fixture, no model is called")
             : inn ? ("signed in", s.Out.Trim(), "the account that signed in to the isolated profile")
                   : ("not signed in", "The isolated profile has no sign-in; the owner's own profile is not used. " + s.Out.Trim(), "whichever account signs in to the isolated profile");
    }

    public static RuntimeInfo Missing(string name, string why) => new(name, "", false, false, "", [], [], "unknown", "", "not checked", "n/a", why);

    /// <summary>
    /// One task, one prompt, inside the boundary with the project's tool policy. Completion is only the runtime's documented terminal success event. Outcome: completed, failed or cancelled.
    /// </summary>
    public async Task<RunRecord> Run(CodeWork work, string task, string prompt, CancellationToken ct, ToolPolicy? policy = null)
    {
        var d = Discover();
        if (!d.Found) throw new RuntimeRefused("not_found", $"{Name} is not available: no executable at {exe}.");
        if (d.Isolation != "enforced") throw new RuntimeRefused("isolation_unavailable", $"{Name} was not started: {d.Isolation}.");
        if (!d.Identified) throw new RuntimeRefused("not_identified", $"{Name} is not available: {d.Detail}");
        if (d.MissingCapabilities.Count > 0) throw new RuntimeRefused("missing_capability", $"{Name} is not available: it does not list {string.Join(", ", d.MissingCapabilities)}.");
        if (!d.SignedIn) throw new RuntimeRefused("not_signed_in", $"{Name} was not started: it is not signed in inside the isolated profile. {d.SignInDetail}");
        policy ??= ToolPolicy.Default;
        string wt = work.TaskPath(task);
        List<string> args;
        if (Name == "claude")
        {
            args = ["-p", "--output-format", "stream-json", "--verbose", "--permission-mode", "acceptEdits", "--allowedTools", .. policy.AllowedTools, "--disallowedTools", "Bash", "WebFetch", "WebSearch", "--strict-mcp-config", "--max-turns", "8", "--no-session-persistence"];
            foreach (var p in policy.PluginDirs) { args.Add("--plugin-dir"); args.Add(p); }
        }
        else args = ["exec", "--json", "--ephemeral", "--ignore-user-config", "--skip-git-repo-check", "--sandbox", "workspace-write", "--cd", wt, "-"];
        LastArgs = args;
        await Task.Yield(); // the wait loop below blocks a worker thread; the caller must be free to cancel
        using var run = Launch(args, wt, prompt, policy.PluginDirs);
        string session = ""; List<string> tools = []; string outcome = "completed", detail = ""; double? cost = null; bool terminal = false;
        using var reg = ct.Register(run.Kill);
        long pos = 0; var partial = new StringBuilder();
        while (true)
        {
            bool exited = run.Wait(TimeSpan.FromMilliseconds(100));
            string chunk = ReadFrom(run.OutFile, ref pos);
            partial.Append(chunk);
            for (int nl; (nl = partial.ToString().IndexOf('\n')) >= 0;)
            {
                string line = partial.ToString(0, nl).Trim(); partial.Remove(0, nl + 1);
                Absorb(line, ref session, tools, ref terminal, ref outcome, ref detail, ref cost);
            }
            if (exited && chunk.Length == 0) break;
        }
        if (partial.Length > 0) Absorb(partial.ToString().Trim(), ref session, tools, ref terminal, ref outcome, ref detail, ref cost);
        if (ct.IsCancellationRequested) { outcome = "cancelled"; detail = "Stopped by the owner."; }
        else if (outcome == "completed" && !terminal) { outcome = "failed"; detail = $"No terminal success event from {Name} (exit {run.ExitCode}). {run.ReadErr().Trim()}"; }
        else if (outcome == "completed" && run.ExitCode != 0) { outcome = "failed"; detail = $"{Name} reported success but exited {run.ExitCode}. {run.ReadErr().Trim()}"; }
        var patch = work.Patch(task);
        var rec = new RunRecord(Name, session, tools, outcome, detail, patch.Hash, patch.Files, cost, d.Version);
        work.RecordRun(task, rec, args);
        return rec;
    }

    private static string ReadFrom(string file, ref long pos)
    {
        try
        {
            using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (f.Length <= pos) return "";
            f.Position = pos; var buf = new byte[f.Length - pos]; int n = f.Read(buf, 0, buf.Length); pos += n;
            return Encoding.UTF8.GetString(buf, 0, n);
        }
        catch (IOException) { return ""; }
    }

    private void Absorb(string line, ref string session, List<string> tools, ref bool terminal, ref string outcome, ref string detail, ref double? cost)
    {
        if (line.Length == 0) return;
        JsonElement e;
        try { using var doc = JsonDocument.Parse(line); e = doc.RootElement.Clone(); } catch (JsonException) { return; }
        if (e.ValueKind != JsonValueKind.Object) return;
        string type = e.TryGetProperty("type", out var ty) ? ty.GetString() ?? "" : "";
        foreach (var k in new[] { "session_id", "thread_id" }) if (session == "" && e.TryGetProperty(k, out var sid)) session = sid.GetString() ?? "";
        if (type == "assistant" && e.TryGetProperty("message", out var msg) && msg.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
            foreach (var part in content.EnumerateArray())
                if (part.TryGetProperty("type", out var pt) && pt.GetString() == "tool_use" && part.TryGetProperty("name", out var tn)) tools.Add(tn.GetString() ?? "?");
        if (type == "item.completed" && e.TryGetProperty("item", out var item) && item.TryGetProperty("type", out var it) && it.GetString() is "command_execution" or "file_change" or "mcp_tool_call") tools.Add(it.GetString()!);
        if (Name == "claude" && type == "result")
        {
            bool err = e.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True;
            string sub = e.TryGetProperty("subtype", out var st) ? st.GetString() ?? "" : "";
            if (!err && sub == "success") terminal = true; else { outcome = "failed"; detail = e.TryGetProperty("result", out var rr) ? rr.GetString() ?? sub : sub; }
            if (e.TryGetProperty("total_cost_usd", out var c) && c.ValueKind == JsonValueKind.Number) cost = c.GetDouble();
        }
        if (Name == "codex")
        {
            if (type == "turn.completed") terminal = true;
            else if (type is "turn.failed" or "error") { outcome = "failed"; detail = e.TryGetProperty("message", out var m) ? m.GetString() ?? type : e.TryGetProperty("error", out var er) ? er.GetRawText() : type; }
        }
    }
}
