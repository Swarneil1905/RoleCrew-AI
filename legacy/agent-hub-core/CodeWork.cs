using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMind.AgentHub.Core;

public sealed record PatchInfo(string Hash, string Text, IReadOnlyList<string> Files);
public sealed record Approval(string Id, string Kind, string Task, string Action, string Workspace, string Revision, DateTimeOffset Expires, string State);
public sealed record CheckResult(string Task, string PatchHash, string Command, int Exit, string Output, bool Fresh, bool Mutated);
public sealed record IntegrationPreview(PatchInfo Patch, bool Applies, string Conflict, IReadOnlyList<string> OwnerChanges, IReadOnlyList<string> Overlap);
public sealed record IntegrationResult(bool Applied, bool Already, string Reason, string PatchHash);
public sealed record DispatchResult(string Key, string State, string Result, bool Sent);
public sealed record CodeEvent(long Seq, string Kind, string Task, string Data);

/// <summary>
/// The local code-change ledger: task workspaces (git worktrees), owner approvals bound to an exact action, patch-specific checks, one-time integration and
/// the receipts for each. Kept in its own SQLite file beside the workspace so it never changes the project schema; it is not part of export, restore or replay yet.
/// </summary>
public sealed class CodeWork
{
    public string Root { get; }
    private readonly string db;
    private readonly Func<DateTimeOffset> now;
    /// <summary>Test seam: return true for a boundary name ("reserve", "commit") to fail that write as if storage had failed.</summary>
    public Func<string, bool>? Fault { get; set; }

    public CodeWork(string root, Func<DateTimeOffset>? clock = null)
    {
        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
        db = Path.Combine(Root, "codework.db");
        now = clock ?? (() => DateTimeOffset.UtcNow);
        Run("""
            CREATE TABLE IF NOT EXISTS events(seq INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT NOT NULL, task TEXT NOT NULL, data TEXT NOT NULL, at TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS tasks(id TEXT PRIMARY KEY, repo TEXT NOT NULL, branch TEXT NOT NULL, path TEXT NOT NULL, owner TEXT NOT NULL, state TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS approvals(id TEXT PRIMARY KEY, kind TEXT, task TEXT, action TEXT, workspace TEXT, revision TEXT, expires TEXT, state TEXT, seq INTEGER);
            CREATE TABLE IF NOT EXISTS checks(id INTEGER PRIMARY KEY AUTOINCREMENT, task TEXT, patch_hash TEXT, command TEXT, exit INTEGER, output TEXT, mutated INTEGER, at TEXT);
            CREATE TABLE IF NOT EXISTS integrations(task TEXT, patch_hash TEXT, dest TEXT, state TEXT, result TEXT, PRIMARY KEY(task, patch_hash));
            CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT);
            CREATE TABLE IF NOT EXISTS registered_checks(name TEXT PRIMARY KEY, exe TEXT NOT NULL, args TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS reservations(key TEXT PRIMARY KEY, task TEXT, state TEXT, result TEXT);
            CREATE TABLE IF NOT EXISTS tool_grants(server TEXT, tool TEXT, schema_hash TEXT, state TEXT, PRIMARY KEY(server, tool));
            CREATE TABLE IF NOT EXISTS disabled(project TEXT, runtime TEXT, item TEXT, PRIMARY KEY(project, runtime, item));
            """);
    }

    // storage -------------------------------------------------------------------------------------------------------------------------------------
    private SqliteConnection Open() { var c = new SqliteConnection($"Data Source={db};Pooling=false"); c.Open(); using var p = c.CreateCommand(); p.CommandText = "PRAGMA busy_timeout=5000"; p.ExecuteNonQuery(); return c; }
    private void Run(string sql, params (string, object?)[] args) { using var c = Open(); Exec(c, sql, args); }
    private static void Exec(SqliteConnection c, string sql, (string, object?)[] args, SqliteTransaction? tx = null)
    {
        using var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }
    private T? One<T>(string sql, params (string, object?)[] args)
    {
        using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        var r = cmd.ExecuteScalar();
        return r is null or DBNull ? default : (T)Convert.ChangeType(r, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T));
    }
    private void Event(SqliteConnection c, SqliteTransaction? tx, string kind, string task, object data) =>
        Exec(c, "INSERT INTO events(kind,task,data,at) VALUES($k,$t,$d,$a)", [("$k", kind), ("$t", task), ("$d", JsonSerializer.Serialize(data)), ("$a", now().ToString("O"))], tx);
    private void Event(string kind, string task, object data) { using var c = Open(); Event(c, null, kind, task, data); }

    public IReadOnlyList<CodeEvent> Events(string? task = null)
    {
        using var c = Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT seq,kind,task,data FROM events" + (task == null ? "" : " WHERE task=$t") + " ORDER BY seq";
        if (task != null) cmd.Parameters.AddWithValue("$t", task);
        using var r = cmd.ExecuteReader(); List<CodeEvent> l = [];
        while (r.Read()) l.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3)));
        return l;
    }
    public int EventCount => One<int>("SELECT COUNT(*) FROM events");

    // git -----------------------------------------------------------------------------------------------------------------------------------------
    public static (int Exit, string Out) Git(string dir, string[] args, string? stdin = null)
    {
        var psi = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = stdin != null, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = new UTF8Encoding(false) };
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        foreach (var a in new[] { "-C", dir, "-c", "user.name=Agent Hub", "-c", "user.email=agent-hub@localhost", "-c", "core.autocrlf=false", "-c", "core.safecrlf=false" }) psi.ArgumentList.Add(a);
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        if (stdin != null) { p.StandardInput.Write(stdin); p.StandardInput.Close(); }
        var err = p.StandardError.ReadToEndAsync();
        string o = p.StandardOutput.ReadToEnd(); p.WaitForExit();
        return (p.ExitCode, p.ExitCode == 0 ? o : o + err.Result);
    }
    private static string Sha(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    // task workspaces (AH38) ----------------------------------------------------------------------------------------------------------------------
    public string TaskPath(string task) => One<string>("SELECT path FROM tasks WHERE id=$i", ("$i", task)) ?? throw new InvalidOperationException("Unknown task " + task);

    /// <summary>A private worktree and branch for one task. The owner's checkout is never the place a worker writes.</summary>
    public string StartTask(string repo, string task, string owner = "agent-hub")
    {
        string path = Path.Combine(Root, "tasks", task), branch = "agenthub/" + task;
        var r = Git(repo, ["worktree", "add", "-b", branch, path]);
        if (r.Exit != 0) throw new InvalidOperationException("Could not create the task workspace: " + r.Out.Trim());
        using var c = Open(); using var tx = c.BeginTransaction();
        Exec(c, "INSERT INTO tasks VALUES($i,$r,$b,$p,$o,'active')", [("$i", task), ("$r", Path.GetFullPath(repo)), ("$b", branch), ("$p", path), ("$o", owner)], tx);
        Event(c, tx, "task_started", task, new { repo = Path.GetFullPath(repo), branch, path, owner });
        tx.Commit();
        return path;
    }

    /// <summary>Cancel removes the task's workspace and branch but saves whatever it changed as a patch first. Nothing outside the worktree is touched.</summary>
    public string? CancelTask(string task)
    {
        var (repo, branch, path) = Row(task);
        string? saved = null;
        if (Directory.Exists(path))
        {
            var p = Patch(task);
            if (p.Text.Length > 0)
            {
                Directory.CreateDirectory(Path.Combine(Root, "abandoned"));
                saved = Path.Combine(Root, "abandoned", task + ".patch");
                File.WriteAllText(saved, p.Text, new UTF8Encoding(false));
            }
            Git(repo, ["worktree", "remove", "--force", path]);
        }
        Git(repo, ["branch", "-D", branch]);
        Run("UPDATE tasks SET state='cancelled' WHERE id=$i", ("$i", task));
        Event("task_cancelled", task, new { savedPatch = saved });
        return saved;
    }

    private (string Repo, string Branch, string Path) Row(string task)
    {
        using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT repo,branch,path FROM tasks WHERE id=$i"; cmd.Parameters.AddWithValue("$i", task);
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetString(0), r.GetString(1), r.GetString(2)) : throw new InvalidOperationException("Unknown task " + task);
    }

    /// <summary>After a relaunch: worktrees under this root that no active task owns are orphans (removed when <paramref name="clean"/>); active tasks whose folder is gone are marked lost.</summary>
    public IReadOnlyList<string> Reconcile(bool clean)
    {
        List<string> report = [];
        using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT id,repo,path,state FROM tasks";
        List<(string id, string repo, string path, string state)> rows = [];
        using (var r = cmd.ExecuteReader()) while (r.Read()) rows.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)));
        foreach (var t in rows.Where(t => t.state == "active" && !Directory.Exists(t.path))) { Run("UPDATE tasks SET state='lost' WHERE id=$i", ("$i", t.id)); report.Add($"lost:{t.id}"); }
        string tasks = Path.Combine(Root, "tasks");
        if (Directory.Exists(tasks))
            foreach (var dir in Directory.GetDirectories(tasks))
                if (!rows.Any(t => t.state == "active" && Path.GetFullPath(t.path) == Path.GetFullPath(dir)))
                {
                    report.Add("orphan:" + Path.GetFileName(dir));
                    if (clean)
                    {
                        var repos = rows.Select(t => t.repo).Distinct().ToList(); // an orphan has no row, so every repository this root has served is asked
                        foreach (var repo in repos) Git(repo, ["worktree", "remove", "--force", dir]);
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                        foreach (var repo in repos) Git(repo, ["worktree", "prune"]);
                    }
                }
        if (report.Count > 0) Event("reconciled", "-", new { report, clean });
        return report;
    }

    public PatchInfo Patch(string task)
    {
        string wt = TaskPath(task);
        Git(wt, ["add", "-A"]);
        var d = Git(wt, ["diff", "--cached", "--binary", "HEAD"]);
        var n = Git(wt, ["diff", "--cached", "--name-only", "HEAD"]);
        string text = d.Exit == 0 ? d.Out : "";
        return new(Sha(text), text, n.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    // approvals (AH37) ----------------------------------------------------------------------------------------------------------------------------
    private static string Canon(string path) => Path.GetFullPath(path).TrimEnd('\\', '/');
    private static bool SameDir(string a, string b) => string.Equals(Canon(a), Canon(b), StringComparison.OrdinalIgnoreCase);
    private static string ApprovalHash(Approval a) => Sha($"{a.Id}|{a.Kind}|{a.Task}|{a.Action}|{a.Workspace}|{a.Revision}|{a.Expires:O}");

    private static T? Q<T>(SqliteConnection c, SqliteTransaction? tx, string sql, params (string, object?)[] args)
    {
        using var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        var r = cmd.ExecuteScalar();
        return r is null or DBNull ? default : (T)Convert.ChangeType(r, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T));
    }

    /// <summary>A question for the owner. The action text is what the window shows; the answer applies to exactly this action, workspace and revision until it expires.</summary>
    public Approval Request(string kind, string task, string action, string workspace, string revision, TimeSpan ttl)
    {
        var a = new Approval("ap-" + Guid.NewGuid().ToString("N")[..10], kind, task, action, Canon(workspace), revision, now() + ttl, "pending");
        using var c = Open(); using var tx = c.BeginTransaction();
        Exec(c, "INSERT INTO approvals VALUES($i,$k,$t,$a,$w,$r,$e,'pending',(SELECT COALESCE(MAX(seq),0)+1 FROM approvals))", [("$i", a.Id), ("$k", kind), ("$t", task), ("$a", action), ("$w", a.Workspace), ("$r", revision), ("$e", a.Expires.ToString("O"))], tx);
        Event(c, tx, "approval_requested", task, new { a.Id, kind, action, a.Workspace, revision, expires = a.Expires });
        tx.Commit(); return a;
    }

    public void Decide(string id, bool approve) => Transition(id, approve ? "approved" : "declined", "pending");
    public void Revoke(string id) => Transition(id, "revoked", "approved");
    private void Transition(string id, string to, string from)
    {
        using var c = Open(); using var tx = c.BeginTransaction();
        var a = Get(c, tx, id) ?? throw new InvalidOperationException("Unknown approval " + id);
        if (a.State != from) throw new InvalidOperationException($"Approval {id} is {a.State}, not {from}.");
        Move(c, tx, a, to);
        tx.Commit();
    }
    private void Move(SqliteConnection c, SqliteTransaction tx, Approval a, string to)
    {
        Exec(c, "UPDATE approvals SET state=$s WHERE id=$i", [("$s", to), ("$i", a.Id)], tx);
        Event(c, tx, "approval_" + to, a.Task, new { a.Id, a.Kind, a.Action, a.Workspace, a.Revision, expires = a.Expires, receipt = ApprovalHash(a) });
    }

    public Approval? Get(string id) { using var c = Open(); return Get(c, null, id); }
    private static Approval? Get(SqliteConnection c, SqliteTransaction? tx, string id)
    {
        using var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = "SELECT id,kind,task,action,workspace,revision,expires,state FROM approvals WHERE id=$i"; cmd.Parameters.AddWithValue("$i", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), DateTimeOffset.Parse(r.GetString(6)), r.GetString(7)) : null;
    }

    /// <summary>Spends the newest matching approval once. Anything else (none, declined, revoked, expired, a different revision or action, already used) needs a new owner decision.</summary>
    public (bool Ok, string Reason) Authorize(string kind, string task, string action, string workspace, string revision)
    {
        using var c = Open(); using var tx = c.BeginTransaction();
        var r = AuthorizeIn(c, tx, kind, task, action, workspace, revision);
        tx.Commit(); return r;
    }

    /// <summary>The same decision inside the caller's transaction, so spending the approval and recording what it was spent on commit or fail together.</summary>
    private (bool Ok, string Reason) AuthorizeIn(SqliteConnection c, SqliteTransaction tx, string kind, string task, string action, string workspace, string revision)
    {
        string ws = Canon(workspace);
        var id = Q<string>(c, tx, "SELECT id FROM approvals WHERE kind=$k AND task=$t AND workspace=$w COLLATE NOCASE ORDER BY seq DESC LIMIT 1", ("$k", kind), ("$t", task), ("$w", ws));
        var a = id == null ? null : Get(c, tx, id);
        string reason = a == null ? "no_approval" : a.State switch { "pending" => "not_decided", "declined" => "declined", "revoked" => "revoked", "used" => "already_used", _ => "" };
        if (reason == "" && a!.Expires <= now()) reason = "expired";
        if (reason == "" && a!.Revision != revision) reason = "revision_changed";
        if (reason == "" && a!.Action != action) reason = "action_changed";
        if (reason != "") { Event(c, tx, "authorization_refused", task, new { kind, action, revision, reason, approval = id }); return (false, reason); }
        Move(c, tx, a!, "used");
        return (true, "");
    }

    // registered checks on the exact patch (AH41) --------------------------------------------------------------------------------------------------
    public sealed record RegisteredCheck(string Name, string Exe, IReadOnlyList<string> Args)
    { public string Display => Exe + (Args.Count == 0 ? "" : " " + string.Join(" ", Args)); }

    /// <summary>The owner registers a check as a program and its arguments. A task can run only a registered check, by name, and it is never handed to a shell.</summary>
    public void RegisterCheck(string name, string exe, IEnumerable<string> args)
    {
        var a = args.ToList();
        Run("INSERT INTO registered_checks VALUES($n,$e,$a) ON CONFLICT(name) DO UPDATE SET exe=$e, args=$a", ("$n", name), ("$e", exe), ("$a", JsonSerializer.Serialize(a)));
        Event("check_registered", "-", new { name, exe, args = a });
    }
    public IReadOnlyList<RegisteredCheck> Checks()
    {
        using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT name,exe,args FROM registered_checks ORDER BY name";
        using var r = cmd.ExecuteReader(); List<RegisteredCheck> l = [];
        while (r.Read()) l.Add(new(r.GetString(0), r.GetString(1), JsonSerializer.Deserialize<List<string>>(r.GetString(2)) ?? []));
        return l;
    }

    /// <summary>The launch path for anything a coding worker runs as a shell string. Only fixtures use it; checks and runtimes use structured launches.</summary>
    public SandboxResult RunWorker(string task, string command, params string[] readOnlyFolders)
    {
        var st = Sandbox.Status();
        if (!st.Enforced) throw new InvalidOperationException("Workers run only inside the isolation boundary, and it is off here: " + st.Detail);
        var r = Sandbox.RunShell(command, TaskPath(task), TimeSpan.FromSeconds(60), readOnlyFolders);
        Event("worker_run", task, new { command, exit = r.ExitCode, timedOut = r.TimedOut, boundary = st.Boundary });
        return r;
    }

    /// <summary>
    /// Runs a registered check in the task workspace inside the boundary and attaches the result to the patch as it was when the check started. If the check changes the workspace, the result
    /// comes back already stale, exactly as <see cref="LatestCheck"/> will report it.
    /// </summary>
    public CheckResult RunCheck(string task, string name)
    {
        var rc = Checks().FirstOrDefault(k => k.Name == name) ?? throw new InvalidOperationException($"'{name}' is not a registered check for this project.");
        var st = Sandbox.Status();
        if (!st.Enforced) throw new InvalidOperationException("Checks run only inside the isolation boundary, and it is off here: " + st.Detail);
        string exe = CliRuntime.Resolve(rc.Exe)?.Exe ?? throw new InvalidOperationException($"The check program '{rc.Exe}' was not found.");
        string wt = TaskPath(task), home = Path.Combine(Root, "profiles", "checks", "home"); Directory.CreateDirectory(Path.Combine(home, "tmp"));
        string before = Patch(task).Hash;
        using var run = Sandbox.Start(new(exe, rc.Args, wt, Sandbox.CleanEnv(home), null, false, [Path.GetDirectoryName(exe)!], [wt, home], Path.Combine(Root, "profiles", "checks", "logs")));
        bool done = run.Wait(TimeSpan.FromSeconds(60)); if (!done) run.Kill();
        string output = ""; try { output = File.ReadAllText(run.OutFile) + run.ReadErr(); } catch (IOException) { }
        if (output.Length > 4000) output = output[..4000];
        int exit = done ? run.ExitCode : -1;
        string after = Patch(task).Hash; bool fresh = before == after;
        Run("INSERT INTO checks(task,patch_hash,command,exit,output,mutated,at) VALUES($t,$h,$c,$e,$o,$m,$a)", ("$t", task), ("$h", before), ("$c", rc.Name + ": " + rc.Display), ("$e", exit), ("$o", output), ("$m", fresh ? 0 : 1), ("$a", now().ToString("O")));
        Event("check_run", task, new { patch = before, check = rc.Name, command = rc.Display, exit, timedOut = !done, mutated = !fresh, patchAfter = after, boundary = st.Boundary });
        return new(task, before, rc.Name + ": " + rc.Display, exit, output, fresh, !fresh);
    }

    /// <summary>The newest check for this task, and whether it still describes the patch as it is now.</summary>
    public CheckResult? LatestCheck(string task)
    {
        string? h = null, cmd = null, output = null; int exit = 0, mut = 0;
        using (var c = Open())
        {
            using var q = c.CreateCommand(); q.CommandText = "SELECT patch_hash,command,exit,output,mutated FROM checks WHERE task=$t ORDER BY id DESC LIMIT 1"; q.Parameters.AddWithValue("$t", task);
            using var r = q.ExecuteReader();
            if (r.Read()) (h, cmd, exit, output, mut) = (r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetInt32(4));
        }
        return h == null ? null : new(task, h, cmd!, exit, output!, h == Patch(task).Hash, mut == 1);
    }

    // integration (AH42) --------------------------------------------------------------------------------------------------------------------------
    public IntegrationPreview Preview(string task, string dest)
    {
        var p = Patch(task);
        string tmp = Path.Combine(Root, "preview-" + p.Hash[..8] + ".patch");
        File.WriteAllText(tmp, p.Text, new UTF8Encoding(false));
        var chk = Git(dest, ["apply", "--check", tmp]);
        var status = Git(dest, ["status", "--porcelain", "--untracked-files=all"]).Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l[3..].Trim().Trim('"')).ToList();
        File.Delete(tmp);
        return new(p, chk.Exit == 0, chk.Exit == 0 ? "" : chk.Out.Trim(), status, p.Files.Intersect(status).ToList());
    }

    private (string State, string Dest, string? Result)? IntegrationRow(string task, string hash)
    {
        using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT state,dest,result FROM integrations WHERE task=$t AND patch_hash=$h"; cmd.Parameters.AddWithValue("$t", task); cmd.Parameters.AddWithValue("$h", hash);
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)) : null;
    }

    private Dictionary<string, string> HashesIn(string dest, IEnumerable<string> files) =>
        files.ToDictionary(f => f, f => File.Exists(Path.Combine(dest, f)) ? Git(dest, ["hash-object", "--", f]).Out.Trim() : "deleted");

    /// <summary>
    /// Applies the accepted patch to the destination working tree, once. The stored destination is compared on every path, including recovery. Spending the approval and recording the intent
    /// are one transaction; an interruption after the apply is recognised by the change already being in place.
    /// </summary>
    public IntegrationResult Integrate(string task, string dest, string patchHash)
    {
        var p = Patch(task);
        if (p.Hash != patchHash) return new(false, false, "revision_changed", p.Hash);
        var row = IntegrationRow(task, patchHash);
        if (row != null && !SameDir(row.Value.Dest, dest)) { Event("integration_refused", task, new { patch = patchHash, requested = Canon(dest), recorded = row.Value.Dest, reason = "different_destination" }); return new(false, false, "different_destination", patchHash); }
        if (row is { State: "applied" }) return new(true, true, "", patchHash);
        string tmp = Path.Combine(Root, "apply-" + patchHash[..8] + ".patch");
        File.WriteAllText(tmp, p.Text, new UTF8Encoding(false));
        try
        {
            if (row is { State: "applying" } && Git(dest, ["apply", "--check", "--reverse", tmp]).Exit == 0) // a crash after the apply, before the record
            {
                Finish(task, patchHash, dest, p.Files, true);
                return new(true, true, "", patchHash);
            }
            if (row == null)
            {
                using var c = Open(); using var tx = c.BeginTransaction();
                var (ok, reason) = AuthorizeIn(c, tx, "integrate", task, "apply " + patchHash, dest, patchHash);
                if (!ok) { tx.Commit(); return new(false, false, reason, patchHash); }
                Exec(c, "INSERT INTO integrations VALUES($t,$h,$d,'applying',NULL)", [("$t", task), ("$h", patchHash), ("$d", Canon(dest))], tx);
                Event(c, tx, "integration_intent", task, new { patch = patchHash, dest = Canon(dest) });
                if (Fault?.Invoke("intent") == true) throw new IOException("Simulated storage failure while recording the integration intent."); // rolls back the approval with it
                tx.Commit();
            }
            var ap = Git(dest, ["apply", tmp]);
            if (ap.Exit != 0) return new(false, false, "conflict: " + ap.Out.Trim(), patchHash);
            if (Fault?.Invoke("applied") == true) throw new IOException("Simulated interruption after the apply and before the record.");
            Finish(task, patchHash, dest, p.Files, false);
            return new(true, false, "", patchHash);
        }
        finally { File.Delete(tmp); }
    }

    private void Finish(string task, string hash, string dest, IReadOnlyList<string> files, bool recovered)
    {
        var result = HashesIn(dest, files);
        Run("UPDATE integrations SET state='applied', result=$r WHERE task=$t AND patch_hash=$h", ("$r", JsonSerializer.Serialize(result)), ("$t", task), ("$h", hash));
        Event("integrated", task, new { patch = hash, dest = Canon(dest), files, result, recovered });
    }

    /// <summary>Publication is its own decision: a local commit of only the integrated files, and only if they still hold exactly what was accepted. Pushing is not done here.</summary>
    public (bool Ok, string Detail) Publish(string task, string dest, string message)
    {
        var p = Patch(task);
        var row = IntegrationRow(task, p.Hash);
        if (row is not { State: "applied" }) return (false, "not_integrated");
        if (!SameDir(row.Value.Dest, dest)) { Event("publish_refused", task, new { patch = p.Hash, requested = Canon(dest), recorded = row.Value.Dest, reason = "different_destination" }); return (false, "different_destination"); }
        var accepted = JsonSerializer.Deserialize<Dictionary<string, string>>(row.Value.Result ?? "{}") ?? [];
        var now = HashesIn(dest, accepted.Keys);
        var changed = accepted.Where(kv => now[kv.Key] != kv.Value).Select(kv => kv.Key).ToList();
        if (changed.Count > 0) { Event("publish_refused", task, new { patch = p.Hash, reason = "owner_edit_since_integration", files = changed }); return (false, "owner_edit_since_integration: " + string.Join(", ", changed)); }
        var (ok, reason) = Authorize("publish", task, "commit " + p.Hash, dest, p.Hash);
        if (!ok) return (false, reason);
        string[] files = [.. accepted.Keys];
        Git(dest, ["add", "--", .. files]);
        var c = Git(dest, ["commit", "-m", message, "--", .. files]);
        if (c.Exit != 0) return (false, c.Out.Trim());
        string sha = Git(dest, ["rev-parse", "HEAD"]).Out.Trim();
        Event("published", task, new { patch = p.Hash, commit = sha, dest = Canon(dest), files });
        return (true, sha);
    }

    public string? Setting(string key) => One<string>("SELECT value FROM settings WHERE key=$k", ("$k", key));
    public void SetSetting(string key, string? value) { if (string.IsNullOrWhiteSpace(value)) Run("DELETE FROM settings WHERE key=$k", ("$k", key)); else Run("INSERT INTO settings VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$k", key), ("$v", value)); }

    // what the window shows, rebuilt from the ledger ------------------------------------------------------------------------------------------------
    public void Assign(string task, string title, string runtime, string prompt) => Event("task_assigned", task, new { title, runtime, prompt });
    public void RecordRun(string task, RunRecord r, IEnumerable<string> argv) => Event("run", task, new { r.Runtime, r.Session, r.Tools, r.Outcome, r.Detail, revision = r.Revision, r.Files, argv, r.CostUsd, r.Identity, fixture = r.IsFixture });

    /// <summary>Whether an unspent, unexpired approval exists for exactly this revision and destination, and a plain sentence about the newest approval otherwise.</summary>
    public (bool Approved, string Note) ApprovalFor(string task, string revision, string dest)
    {
        if (revision.Length == 0) return (false, "No revision to approve yet.");
        using var c = Open();
        var id = Q<string>(c, null, "SELECT id FROM approvals WHERE kind='integrate' AND task=$t AND workspace=$w COLLATE NOCASE ORDER BY seq DESC LIMIT 1", ("$t", task), ("$w", Canon(dest)));
        var a = id == null ? null : Get(c, null, id);
        if (a == null) return (false, "Not approved yet.");
        if (a.Revision != revision) return (false, "The patch changed after it was approved. Read the new revision and approve it.");
        return a.State switch
        {
            "approved" when a.Expires <= now() => (false, "The approval expired. Approve this revision again."),
            "approved" => (true, $"Approved until {a.Expires.LocalDateTime:t}."),
            "used" => (false, "That approval was already used."),
            "declined" => (false, "Declined."),
            "revoked" => (false, "The approval was revoked."),
            _ => (false, "Not approved yet."),
        };
    }

    public sealed record TaskSummary(string Id, string Title, string Runtime, string State, string Repo, string Revision, string LastRun, string Check, bool CheckFresh, string Approval, bool Integrated, bool Published, string Receipt, string Identity, bool Fixture, bool ApprovedForRevision, string ApprovalNote);

    public IReadOnlyList<TaskSummary> Summaries()
    {
        List<(string id, string repo, string path, string state)> rows = [];
        using (var c = Open()) { using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT id,repo,path,state FROM tasks ORDER BY rowid"; using var r = cmd.ExecuteReader(); while (r.Read()) rows.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3))); }
        List<TaskSummary> list = [];
        foreach (var t in rows)
        {
            var ev = Events(t.id);
            string title = t.id, runtime = "";
            foreach (var e in ev.Where(e => e.Kind == "task_assigned")) { using var d = JsonDocument.Parse(e.Data); title = d.RootElement.GetProperty("title").GetString() ?? title; runtime = d.RootElement.GetProperty("runtime").GetString() ?? runtime; }
            string lastRun = "not run", lastRev = "", identity = ""; bool fixture = false;
            foreach (var e in ev.Where(e => e.Kind == "run"))
            {
                using var d = JsonDocument.Parse(e.Data); var r = d.RootElement;
                lastRun = $"{r.GetProperty("Runtime").GetString()}: {r.GetProperty("Outcome").GetString()}"; lastRev = r.GetProperty("revision").GetString() ?? "";
                identity = r.TryGetProperty("Identity", out var id) ? id.GetString() ?? "" : ""; fixture = r.TryGetProperty("fixture", out var fx) && fx.ValueKind == JsonValueKind.True;
                runtime = r.GetProperty("Runtime").GetString() ?? runtime; // the runtime that actually ran, not the one first assigned
            }
            string rev = lastRev; CheckResult? chk = null;
            if (t.state == "active" && Directory.Exists(t.path)) { rev = Patch(t.id).Hash; chk = LatestCheck(t.id); }
            var ap = ev.LastOrDefault(e => e.Kind.StartsWith("approval_") && e.Kind != "approval_requested");
            bool integrated = ev.Any(e => e.Kind == "integrated" && e.Data.Contains(rev)), published = ev.Any(e => e.Kind == "published" && e.Data.Contains(rev));
            string receipt = integrated ? "integrated " + rev[..Math.Min(12, rev.Length)] + (published ? ", published" : ", not published") : "";
            var (approved, note) = ApprovalFor(t.id, rev, t.repo);
            list.Add(new(t.id, title, runtime, t.state, t.repo, rev, lastRun, chk == null ? "no check" : $"{chk.Command}: exit {chk.Exit}", chk?.Fresh ?? false, ap == null ? "none" : ap.Kind["approval_".Length..], integrated, published, receipt, identity, fixture, approved, note));
        }
        return list;
    }

    // lifecycle: backup and erase -------------------------------------------------------------------------------------------------------------------
    /// <summary>Copies a consistent snapshot of the ledger and its saved patches into an export folder (worktrees and run logs are not part of an export).</summary>
    public static void ExportTo(string ledgerRoot, string target)
    {
        string db = Path.Combine(ledgerRoot, "codework.db");
        if (!File.Exists(db)) return;
        string to = Path.Combine(target, "code"); Directory.CreateDirectory(to);
        using (var src = new SqliteConnection($"Data Source={db};Mode=ReadOnly;Pooling=false")) using (var dst = new SqliteConnection($"Data Source={Path.Combine(to, "codework.db")};Pooling=false"))
        { src.Open(); dst.Open(); src.BackupDatabase(dst); }
        string ab = Path.Combine(ledgerRoot, "abandoned");
        if (Directory.Exists(ab)) { Directory.CreateDirectory(Path.Combine(to, "abandoned")); foreach (var f in Directory.EnumerateFiles(ab)) File.Copy(f, Path.Combine(to, "abandoned", Path.GetFileName(f))); }
    }

    /// <summary>Removes the ledger: each active task's worktree and branch in its repository, then the ledger folder. Returns what was removed and what could not be.</summary>
    public static (IReadOnlyList<string> Removed, IReadOnlyList<string> Failed) EraseLedger(string ledgerRoot)
    {
        List<string> removed = [], failed = [];
        if (!Directory.Exists(ledgerRoot)) return (removed, failed);
        string db = Path.Combine(ledgerRoot, "codework.db");
        if (File.Exists(db))
        {
            List<(string repo, string path, string branch)> rows = [];
            try
            {
                using var c = new SqliteConnection($"Data Source={db};Mode=ReadOnly;Pooling=false"); c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT repo,path,branch FROM tasks WHERE state='active'";
                using var r = cmd.ExecuteReader(); while (r.Read()) rows.Add((r.GetString(0), r.GetString(1), r.GetString(2)));
            }
            catch (SqliteException) { }
            foreach (var (repo, path, branch) in rows)
            {
                if (Directory.Exists(repo)) { Git(repo, ["worktree", "remove", "--force", path]); Git(repo, ["branch", "-D", branch]); Git(repo, ["worktree", "prune"]); removed.Add("worktree " + Path.GetFileName(path)); }
            }
        }
        try { Directory.Delete(ledgerRoot, true); removed.Add("code ledger"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed.Add("code ledger (" + e.Message + ")"); }
        return (removed, failed);
    }

    // a write with an external effect (AH101) -----------------------------------------------------------------------------------------------------
    /// <summary>
    /// Reserve (durable) → send once → commit (durable). A storage failure before the reservation sends nothing. A failure at the commit leaves a reservation
    /// that <see cref="Recover"/> settles by asking the receiver whether the key arrived, never by sending again blindly.
    /// </summary>
    public DispatchResult Dispatch(string task, string key, Func<string, string> send)
    {
        var existing = Reservation(key);
        if (existing is { State: "committed" }) return new(key, "committed", existing.Value.Result ?? "", false);
        if (existing is { State: "reserved" }) return new(key, "uncertain", "", false);
        using (var c = Open())
        {
            using var tx = c.BeginTransaction();
            Exec(c, "INSERT INTO reservations VALUES($k,$t,'reserved',NULL)", [("$k", key), ("$t", task)], tx);
            Event(c, tx, "dispatch_reserved", task, new { key });
            if (Fault?.Invoke("reserve") == true) throw new IOException("Simulated storage failure at the reservation.");
            tx.Commit();
        }
        string result = send(key);
        return CommitDispatch(task, key, result, true);
    }

    private DispatchResult CommitDispatch(string task, string key, string result, bool sent)
    {
        using var c = Open(); using var tx = c.BeginTransaction();
        Exec(c, "UPDATE reservations SET state='committed', result=$r WHERE key=$k", [("$r", result), ("$k", key)], tx);
        Event(c, tx, "dispatch_committed", task, new { key, result });
        if (Fault?.Invoke("commit") == true) throw new IOException("Simulated storage failure at the commit.");
        tx.Commit();
        return new(key, "committed", result, sent);
    }

    private (string State, string? Result)? Reservation(string key)
    {
        using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT state,result FROM reservations WHERE key=$k"; cmd.Parameters.AddWithValue("$k", key);
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1)) : null;
    }

    /// <summary>Settles every reservation that never committed. <paramref name="delivered"/> asks the receiver about a key; only a key it has never seen is sent again.</summary>
    public IReadOnlyList<DispatchResult> Recover(Func<string, string?> delivered, Func<string, string> send)
    {
        using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT key,task FROM reservations WHERE state='reserved'";
        List<(string, string)> open = []; using (var r = cmd.ExecuteReader()) while (r.Read()) open.Add((r.GetString(0), r.GetString(1)));
        List<DispatchResult> done = [];
        foreach (var (key, task) in open)
        {
            string? seen = delivered(key);
            done.Add(seen != null ? CommitDispatch(task, key, seen, false) : CommitDispatch(task, key, send(key), true));
        }
        return done;
    }

    // approved tools (AH43) -----------------------------------------------------------------------------------------------------------------------
    public static string SchemaHash(string inputSchemaJson) => Sha(Canonical(JsonDocument.Parse(inputSchemaJson).RootElement));
    private static string Canonical(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => JsonSerializer.Serialize(p.Name) + ":" + Canonical(p.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", e.EnumerateArray().Select(Canonical)) + "]",
        _ => e.GetRawText()
    };

    public void GrantTool(string server, string tool, string schemaHash)
    {
        Run("INSERT INTO tool_grants VALUES($s,$t,$h,'granted') ON CONFLICT(server,tool) DO UPDATE SET schema_hash=$h, state='granted'", ("$s", server), ("$t", tool), ("$h", schemaHash));
        Event("tool_granted", server, new { tool, schemaHash });
    }
    public void RevokeTool(string server, string tool)
    {
        Run("UPDATE tool_grants SET state='revoked' WHERE server=$s AND tool=$t", ("$s", server), ("$t", tool));
        Event("tool_revoked", server, new { tool });
    }

    /// <summary>Calls the tool only while a grant exists for exactly the schema the server declares now.</summary>
    public async Task<(bool Ok, string Reason, string Result)> CallTool(McpClient mcp, string serverId, string tool, string argsJson, CancellationToken ct = default)
    {
        var tools = await mcp.ListTools(ct);
        var t = tools.FirstOrDefault(x => x.Name == tool);
        string? grantHash = null, grantState = null;
        using (var c = Open())
        {
            using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT schema_hash,state FROM tool_grants WHERE server=$s AND tool=$t"; cmd.Parameters.AddWithValue("$s", serverId); cmd.Parameters.AddWithValue("$t", tool);
            using var r = cmd.ExecuteReader();
            if (r.Read()) (grantHash, grantState) = (r.GetString(0), r.GetString(1));
        }
        string reason = t == null ? "unknown_tool" : grantState == null ? "not_authorized" : grantState == "revoked" ? "revoked" : grantHash != SchemaHash(t.InputSchema) ? "schema_changed" : "";
        if (reason != "") { Event("tool_refused", serverId, new { tool, reason }); return (false, reason, ""); }
        string result = await mcp.Call(tool, argsJson, ct);
        Event("tool_called", serverId, new { tool, args = argsJson, result });
        return (true, "", result);
    }

    // project-specific disablement (AH44) ---------------------------------------------------------------------------------------------------------
    public void SetDisabled(string project, string runtime, string item, bool disabled)
    {
        Run(disabled ? "INSERT OR IGNORE INTO disabled VALUES($p,$r,$i)" : "DELETE FROM disabled WHERE project=$p AND runtime=$r AND item=$i", ("$p", project), ("$r", runtime), ("$i", item));
        Event(disabled ? "item_disabled" : "item_enabled", project, new { runtime, item });
    }
    /// <summary>The tools and plugin folders a runtime gets at launch for this project: the default tool list, and only the plugins the project has not disabled.</summary>
    public ToolPolicy PolicyFor(string project, string runtime, IEnumerable<SkillEntry> inventory) =>
        new(ToolPolicy.Default.AllowedTools, Effective(project, runtime, inventory).Where(e => e.Kind == "plugin").Select(e => e.Path).ToList());

    public IReadOnlyList<SkillEntry> Effective(string project, string runtime, IEnumerable<SkillEntry> inventory)
    {
        using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT item FROM disabled WHERE project=$p AND runtime=$r"; cmd.Parameters.AddWithValue("$p", project); cmd.Parameters.AddWithValue("$r", runtime);
        HashSet<string> off = []; using (var r = cmd.ExecuteReader()) while (r.Read()) off.Add(r.GetString(0));
        return inventory.Where(e => e.Runtime == runtime && !off.Contains(e.Id)).ToList();
    }
}
