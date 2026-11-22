using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using LocalMind.AgentHub.Core;

/// <summary>Day 7 · build, review and integrate a local code change. Disposable repositories, scripted runtimes, one local isolation boundary.</summary>
internal static class CheckpointQ
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Console.WriteLine($"PASS {message}");
    }
    private static (int Exit, string Out) G(string dir, params string[] a) => CodeWork.Git(dir, a);

    private static string Repo(string dir) => CodeFixtures.Repo(dir);

    private static string McpFixture(string dir)
    {
        string js = Path.Combine(dir, "fake-mcp.js");
        File.WriteAllText(js, """
            const fs = require('fs'); const [schemaFile, logFile] = process.argv.slice(2);
            const rl = require('readline').createInterface({ input: process.stdin });
            const reply = (id, result) => console.log(JSON.stringify({ jsonrpc: '2.0', id, result }));
            rl.on('line', l => { const m = JSON.parse(l); if (m.id === undefined) return;
              if (m.method === 'initialize') reply(m.id, { protocolVersion: '2024-11-05', capabilities: { tools: {} }, serverInfo: { name: 'fixture', version: '1' } });
              else if (m.method === 'tools/list') reply(m.id, { tools: [{ name: 'echo', description: 'Echo text', inputSchema: JSON.parse(fs.readFileSync(schemaFile, 'utf8')) }] });
              else if (m.method === 'tools/call') { fs.appendFileSync(logFile, 'call\n'); reply(m.id, { content: [{ type: 'text', text: 'echo:' + m.params.arguments.text }] }); } });
            """);
        return js;
    }

    private static string Node => CliRuntime.Resolve("node")?.Exe ?? throw new InvalidOperationException("node is needed for the scripted runtimes");

    public static async Task Run(string dir)
    {
        Directory.CreateDirectory(dir);
        Isolation(Path.Combine(dir, "iso"));
        Constrain(Path.Combine(dir, "constrain"));
        Effects(Path.Combine(dir, "eff"));
        Workspaces(Path.Combine(dir, "ws"));
        FailedWrite(Path.Combine(dir, "fail"));
        await Claude(Path.Combine(dir, "claude"));
        await Codex(Path.Combine(dir, "codex"));
        PatchChecks(Path.Combine(dir, "pc"));
        Integration(Path.Combine(dir, "int"));
        await Mcp(Path.Combine(dir, "mcp"));
        Skills(Path.Combine(dir, "skills"));
        await Control(Path.Combine(dir, "ctl"));
        await Permissions(Path.Combine(dir, "perm"));
        await TwoRuntimes(Path.Combine(dir, "two"));
        Matrix(Path.Combine(dir, "matrix"));
    }

    // 1 · AH66 ------------------------------------------------------------------------------------------------------------------------------------
    private static void Isolation(string d)
    {
        var st = Sandbox.Status();
        Console.WriteLine($"INFO isolation: {st.Platform} · {st.Boundary} · enforced={st.Enforced} · {st.Detail}");
        Check(OperatingSystem.IsWindows() ? st.Enforced && st.Boundary.StartsWith("AppContainer") : !st.Enforced, "the boundary this platform uses is named and enforced only where it is driven (AppContainer on Windows)");
        Directory.CreateDirectory(Path.Combine(d, "inside")); Directory.CreateDirectory(Path.Combine(d, "outside"));
        File.WriteAllText(Path.Combine(d, "inside", "ok.txt"), "allowed fixture\n");
        File.WriteAllText(Path.Combine(d, "outside", "other.txt"), "synthetic unrelated file\n");
        if (st.Enforced)
        {
            var yes = Sandbox.RunShell("type ok.txt", Path.Combine(d, "inside"), TimeSpan.FromSeconds(20));
            var no = Sandbox.RunShell($"type \"{Path.Combine(d, "outside", "other.txt")}\"", Path.Combine(d, "inside"), TimeSpan.FromSeconds(20));
            Check(yes.ExitCode == 0 && yes.Output.Contains("allowed fixture") && no.ExitCode != 0 && !no.Output.Contains("synthetic"), "inside the boundary the granted folder is readable and a file next to it is refused");
        }
        Sandbox.ForceUnavailable = true;
        try
        {
            var off = Sandbox.Status();
            using var w = new TempWork(d, "off");
            w.Work.StartTask(Repo(Path.Combine(d, "r")), "t1");
            bool refused = false; try { w.Work.RunWorker("t1", "echo hi"); } catch (InvalidOperationException e) { refused = e.Message.Contains("isolation boundary"); }
            Check(!off.Enforced && off.Detail.Length > 0 && refused, "when enforcement is unavailable the status says so with a reason and a worker is refused rather than run unisolated");
        }
        finally { Sandbox.ForceUnavailable = false; }
        var other = CapabilityMatrix.Rows(CliRuntime.Missing("claude", "x"), CliRuntime.Missing("codex", "x"), st).Where(r => r.Platform is "macOS" or "Linux");
        Check(other.Any() && other.All(r => r.Status.StartsWith("unavailable")), "macOS and Linux are listed as unavailable rather than assumed to isolate");
    }

    private sealed class TempWork : IDisposable
    {
        public CodeWork Work { get; }
        public TempWork(string d, string name, Func<DateTimeOffset>? clock = null) => Work = new(Path.Combine(d, name), clock);
        public void Dispose() { }
    }

    // 2 · AH36 ------------------------------------------------------------------------------------------------------------------------------------
    private static void Constrain(string d)
    {
        string repo = Repo(Path.Combine(d, "repo")); var w = new CodeWork(Path.Combine(d, "work"));
        string wt = w.StartTask(repo, "t1");
        File.WriteAllText(Path.Combine(wt, "allowed.txt"), "inside the task workspace\n");
        string outside = Path.Combine(d, "work", "unrelated"); Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "synthetic unrelated file\n");
        var yes = w.RunWorker("t1", "type allowed.txt");
        var no = w.RunWorker("t1", $"type \"{Path.Combine(outside, "secret.txt")}\"");
        var write = w.RunWorker("t1", $"copy allowed.txt \"{Path.Combine(outside, "planted.txt")}\"");
        Check(yes.ExitCode == 0 && yes.Output.Contains("inside the task workspace"), "through the launch path the worker reads the allowed fixture in its own workspace");
        Console.WriteLine($"INFO no={no.ExitCode}:{no.Output.Trim()} write={write.ExitCode}:{write.Output.Trim()} planted={File.Exists(Path.Combine(outside, "planted.txt"))}");
        Check(no.ExitCode != 0 && !no.Output.Contains("synthetic") && write.ExitCode != 0 && !File.Exists(Path.Combine(outside, "planted.txt")), "the same launch path refuses to read or write the unrelated synthetic file");
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port; int hits = 0;
        var accept = Task.Run(() => { try { while (true) { l.AcceptTcpClient().Close(); Interlocked.Increment(ref hits); } } catch (SocketException) { } });
        var net = w.RunWorker("t1", $"curl.exe -s --max-time 5 http://127.0.0.1:{port}/");
        Thread.Sleep(300); int inside = hits;
        using (var c = new TcpClient()) c.Connect(IPAddress.Loopback, port);
        Thread.Sleep(300);
        l.Stop();
        Check(net.ExitCode != 0 && inside == 0 && hits == 1, "ordinary network access from the worker is refused: the listener saw 0 connections from it and 1 from an unisolated control");
        var ev = w.Events("t1").Where(e => e.Kind == "worker_run").ToList();
        Check(ev.Count == 4 && ev.All(e => e.Data.Contains("AppContainer")), "every worker run is recorded with the boundary that applied");
    }

    // 3 · AH37 ------------------------------------------------------------------------------------------------------------------------------------
    private static void Effects(string d)
    {
        var t = DateTimeOffset.Parse("2026-11-21T10:00:00Z"); var w = new CodeWork(Path.Combine(d, "work"), () => t);
        string ws = Path.Combine(d, "dest"); Directory.CreateDirectory(ws);
        var a = w.Request("integrate", "t1", "apply patch r1 to dest", ws, "r1", TimeSpan.FromMinutes(10));
        Check(w.Authorize("integrate", "t1", a.Action, ws, "r1").Reason == "not_decided", "an approval nobody has answered authorizes nothing");
        w.Decide(a.Id, true);
        Check(w.Authorize("integrate", "t1", "apply patch r1 to dest", ws, "r2") is (false, "revision_changed"), "a changed revision needs a new owner decision");
        var b = w.Request("integrate", "t1", "apply patch r1 to dest", ws, "r1", TimeSpan.FromMinutes(10)); w.Decide(b.Id, true);
        t += TimeSpan.FromMinutes(11);
        Check(w.Authorize("integrate", "t1", "apply patch r1 to dest", ws, "r1") is (false, "expired"), "an expired approval needs a new owner decision");
        var c = w.Request("integrate", "t1", "apply patch r1 to dest", ws, "r1", TimeSpan.FromMinutes(10)); w.Decide(c.Id, true);
        Check(w.Authorize("integrate", "t1", "apply something else", ws, "r1") is (false, "action_changed"), "a different action than the one displayed is refused");
        Check(w.Authorize("integrate", "t1", "apply patch r1 to dest", Path.Combine(d, "elsewhere"), "r1").Reason == "no_approval", "a different workspace has no approval");
        Check(w.Authorize("integrate", "t1", "apply patch r1 to dest", ws, "r1").Ok && w.Authorize("integrate", "t1", "apply patch r1 to dest", ws, "r1") is (false, "already_used"), "the matching approval is spent exactly once");
        var rec = w.Events("t1").Count(e => e.Kind is "approval_approved" or "approval_used" or "authorization_refused");
        Check(rec >= 6 && w.Events("t1").Any(e => e.Kind == "approval_approved" && e.Data.Contains("receipt")), "each decision and refusal is recorded with a receipt hash");
    }

    // 4 · AH38 ------------------------------------------------------------------------------------------------------------------------------------
    private static void Workspaces(string d)
    {
        string repo = Repo(Path.Combine(d, "repo")); string root = Path.Combine(d, "work");
        File.WriteAllText(Path.Combine(repo, "notes.txt"), "owner notes\nowner edit in progress\n"); // the owner's uncommitted edit
        var w = new CodeWork(root);
        string a = w.StartTask(repo, "ta"), b = w.StartTask(repo, "tb");
        File.WriteAllText(Path.Combine(a, "a.txt"), "task a\n"); File.WriteAllText(Path.Combine(b, "b.txt"), "task b\n");
        Check(!File.Exists(Path.Combine(a, "b.txt")) && !File.Exists(Path.Combine(b, "a.txt")) && !File.Exists(Path.Combine(repo, "a.txt")) && !File.Exists(Path.Combine(repo, "b.txt")), "two tasks on one repository each see only their own changes and the owner's checkout sees neither");
        string? saved = w.CancelTask("ta");
        Check(saved != null && File.ReadAllText(saved).Contains("task a") && !Directory.Exists(a) && G(repo, "branch", "--list", "agenthub/ta").Out.Trim() == "", "cancelling one task saves its changes as a patch and removes its workspace and branch");
        Check(File.ReadAllText(Path.Combine(b, "b.txt")) == "task b\n" && File.ReadAllText(Path.Combine(repo, "notes.txt")).Contains("owner edit in progress") && G(repo, "status", "--porcelain").Out.Contains("notes.txt"), "the other task's changes and the owner's uncommitted edit are untouched");
        // relaunch: a new instance reads ownership from disk; one folder is lost and one is a stranger
        Directory.Delete(b, true); G(repo, "worktree", "prune");
        string ghost = Path.Combine(root, "tasks", "ghost"); G(repo, "worktree", "add", "-q", "-b", "agenthub/ghost", ghost);
        var again = new CodeWork(root);
        var seen = again.Reconcile(false);
        Check(seen.Contains("lost:tb") && seen.Contains("orphan:ghost") && Directory.Exists(ghost), "after relaunch a vanished task is reported lost and an unowned worktree is reported without being deleted");
        again.Reconcile(true);
        Check(!Directory.Exists(ghost) && G(repo, "worktree", "list", "--porcelain").Out.Split("worktree ").Length == 2, "cleanup removes only the unowned worktree");
    }

    // 5 · AH101 -----------------------------------------------------------------------------------------------------------------------------------
    private static void FailedWrite(string d)
    {
        var w = new CodeWork(Path.Combine(d, "work"));
        var receiver = new Dictionary<string, string>(); int sends = 0;
        string Send(string k) { sends++; receiver[k] = "delivered:" + k; return receiver[k]; }
        int ev0 = w.EventCount;
        w.Fault = s => s == "reserve";
        bool threw = false; try { w.Dispatch("t", "k1", Send); } catch (IOException) { threw = true; }
        Check(threw && sends == 0 && w.EventCount == ev0, "a storage failure at the reservation sends nothing and leaves no event behind");
        w.Fault = null;
        var ok = w.Dispatch("t", "k1", Send);
        Check(ok.Sent && sends == 1 && w.Events().Count(e => e.Kind == "dispatch_committed") == 1, "the retry after that failure sends exactly once");
        w.Fault = s => s == "commit";
        threw = false; try { w.Dispatch("t", "k2", Send); } catch (IOException) { threw = true; }
        int evAfterFail = w.EventCount;
        Check(threw && sends == 2 && receiver.ContainsKey("k2") && w.Dispatch("t", "k2", Send) is { State: "uncertain", Sent: false } && sends == 2, "a storage failure at the commit leaves an uncertain reservation and a repeat does not send again");
        w.Fault = null;
        var again = new CodeWork(Path.Combine(d, "work")); // relaunch
        var rec = again.Recover(k => receiver.GetValueOrDefault(k), Send);
        Check(rec.Count == 1 && rec[0] is { State: "committed", Sent: false } && sends == 2 && again.EventCount == evAfterFail + 1 && again.Dispatch("t", "k2", Send) is { State: "committed", Sent: false } && sends == 2, "recovery asks the receiver, records the commit once and sends nothing more");
        // a key the receiver never saw is the only case that is sent again
        again.Fault = s => s == "commit";
        try { again.Dispatch("t", "k3", _ => "lost-in-flight"); } catch (IOException) { }
        again.Fault = null;
        var rec3 = again.Recover(_ => null, Send);
        Check(rec3.Count == 1 && rec3[0].Sent && sends == 3, "a reservation the receiver never saw is sent exactly once during recovery");
    }

    // 6 · AH39 ------------------------------------------------------------------------------------------------------------------------------------
    private static async Task Claude(string d)
    {
        string repo = Repo(Path.Combine(d, "repo")); var w = new CodeWork(Path.Combine(d, "work"));
        var real = CliRuntime.Locate("claude", null);
        var live = real == null ? CliRuntime.Missing("claude", "not on PATH") : new CliRuntime("claude", real.Value.Exe, real.Value.Prefix, Path.Combine(w.Root, "profiles")).Discover();
        Console.WriteLine($"INFO claude discovery (inside the boundary): found={live.Found} identified={live.Identified} {live.Version} caps=[{string.Join(", ", live.Capabilities)}] missing=[{string.Join(", ", live.MissingCapabilities)}] sign-in={live.SignIn} isolation={live.Isolation} dispatch={live.DispatchState}");
        Check(live.Found && live.Identified && live.Version.Length > 0 && live.MissingCapabilities.Count == 0 && live.Isolation == "enforced", "[live] the installed Claude Code is found and identified by running it inside the boundary, with its version and every capability the app needs");
        Check(!live.SignedIn && live.DispatchState.Contains("not signed in"), "[live] its private profile has no sign-in (the owner's own is not used), and that is reported separately from discovery");
        var rt = CodeFixtures.Scripted("claude", d, w);
        w.StartTask(repo, "ok"); w.StartTask(repo, "bad"); w.StartTask(repo, "stop"); w.StartTask(repo, "nt");
        var info = rt.Discover();
        Check(info.Dispatchable && info.Version.Contains("fixture") && info.Capabilities.Contains("tool allowlist"), "[fixture] a scripted runtime is identified as a fixture and is dispatchable only because it passed discovery, sign-in and isolation");
        var r1 = await rt.Run(w, "ok", "WRITE hello.txt hi there", CancellationToken.None);
        Check(r1 is { Outcome: "completed", Session: "sess-fixture" } && r1.Tools.SequenceEqual(["Write"]) && r1.Files.SequenceEqual(["hello.txt"]) && r1.Revision == w.Patch("ok").Hash, "[fixture] a run reports its session, tool activity and the resulting patch revision");
        var r2 = await rt.Run(w, "bad", "FAKE fail\nWRITE x.txt partial", CancellationToken.None);
        Check(r2.Outcome == "failed" && r2.Detail.Contains("scripted failure") && r2.Files.Contains("x.txt"), "[fixture] a failure is reported as failed, with the partial change still visible as a patch");
        var r4 = await rt.Run(w, "nt", "FAKE noterminal\nWRITE y.txt partial", CancellationToken.None);
        Check(r4.Outcome == "failed" && r4.Detail.Contains("No terminal success event"), "[fixture] a clean exit without the runtime's terminal success event is not recorded as completed");
        using var cts = new CancellationTokenSource(); var run = rt.Run(w, "stop", "FAKE hang\nWRITE z.txt never", cts.Token);
        await Task.Delay(2500); cts.Cancel();
        var r3 = await run; Console.WriteLine($"INFO stop: {r3.Outcome} files=[{string.Join(",", r3.Files)}] detail={r3.Detail}");
        Check(r3.Outcome == "cancelled" && r3.Files.Count == 0, "[fixture] an owner stop ends the whole process tree and is reported as cancelled, distinct from failed and completed");
    }

    // 7 · AH40 ------------------------------------------------------------------------------------------------------------------------------------
    private static async Task Codex(string d)
    {
        string repo = Repo(Path.Combine(d, "repo")); var w = new CodeWork(Path.Combine(d, "work")); w.StartTask(repo, "t");
        var found = CliRuntime.Locate("codex", null);
        Console.WriteLine($"INFO codex located: {found?.Exe ?? "(none)"}");
        Check(CliRuntime.Locate("codex", Path.Combine(d, "no-such-codex.exe")) == null, "an explicitly chosen executable that does not exist is reported missing and does not silently fall back to another");
        if (found != null)
        {
            var live = new CliRuntime("codex", found.Value.Exe, found.Value.Prefix, Path.Combine(w.Root, "profiles")).Discover();
            Console.WriteLine($"INFO codex discovery (inside the boundary): identified={live.Identified} {live.Version} caps=[{string.Join(", ", live.Capabilities)}] missing=[{string.Join(", ", live.MissingCapabilities)}] sign-in={live.SignIn} dispatch={live.DispatchState} detail={live.Detail}");
            Check(live.Found && live.Identified && live.Version.StartsWith("codex-cli") && live.MissingCapabilities.Count == 0 && live.Isolation == "enforced", "[live] Codex is found, identified by running it inside the boundary, and lists JSON output, sandbox, ephemeral, working-directory and no-user-config options");
            bool refused = false; string code = "";
            try { await new CliRuntime("codex", found.Value.Exe, found.Value.Prefix, Path.Combine(w.Root, "profiles")).Run(w, "t", "x", CancellationToken.None); } catch (RuntimeRefused e) { refused = true; code = e.Code; }
            Check(!live.SignedIn && refused && code == "not_signed_in" && w.Patch("t").Files.Count == 0, "[live] inside its private profile Codex is not signed in, so dispatch is refused before any run, and that is reported apart from discovery");
        }
        else Check(false, "Codex was expected on this machine (desktop app or PATH)");
        var rt = CodeFixtures.Scripted("codex", d, w); var id = rt.Discover();
        Check(id.Dispatchable && id.Version.Contains("fixture") && id.Capabilities.Contains("ephemeral sessions"), "[fixture] runtime identity and capabilities are read before dispatch");
        var r = await rt.Run(w, "t", "WRITE c.txt from codex", CancellationToken.None);
        Check(r is { Outcome: "completed", Session: "thr-fixture" } && r.Files.SequenceEqual(["c.txt"]) && r.Tools.Contains("file_change") && r.Revision == w.Patch("t").Hash, "[fixture] session, changed files and output revision are recorded after the turn.completed event");
        w.StartTask(repo, "t3"); var nt = await rt.Run(w, "t3", "FAKE noterminal\nWRITE n.txt x", CancellationToken.None);
        w.StartTask(repo, "t4"); var bad = await rt.Run(w, "t4", "FAKE fail\nWRITE m.txt x", CancellationToken.None);
        Check(nt.Outcome == "failed" && nt.Detail.Contains("No terminal success event") && bad.Outcome == "failed" && bad.Detail.Contains("scripted failure"), "[fixture] no turn.completed, or a turn.failed, is recorded as failed");
        w.StartTask(repo, "t2"); using var cts = new CancellationTokenSource(); var run = rt.Run(w, "t2", "FAKE hang\nWRITE z.txt no", cts.Token);
        await Task.Delay(2500); cts.Cancel();
        Check((await run).Outcome == "cancelled", "[fixture] cancellation is recorded as cancelled");
    }

    // 8 · AH41 ------------------------------------------------------------------------------------------------------------------------------------
    private static void PatchChecks(string d)
    {
        string repo = Repo(Path.Combine(d, "repo")); var w = new CodeWork(Path.Combine(d, "work"));
        w.RegisterCheck("has-ok", "findstr", ["/c:ok", "result.txt"]); w.RegisterCheck("has-zzz", "findstr", ["/c:zzz", "result.txt"]);
        w.RegisterCheck("inject", "findstr", ["/c:ok", "result.txt", "&", "del", "result.txt"]); w.RegisterCheck("generate", "cmd.exe", ["/c", "copy", "result.txt", "generated.txt"]);
        string wt = w.StartTask(repo, "t"); File.WriteAllText(Path.Combine(wt, "result.txt"), "all ok\n");
        var pass = w.RunCheck("t", "has-ok"); var fail = w.RunCheck("t", "has-zzz");
        string h1 = w.Patch("t").Hash;
        Check(pass.Exit == 0 && pass.Output.Contains("all ok") && pass.PatchHash == h1 && pass.Fresh && fail.Exit != 0 && w.LatestCheck("t")!.Command.Contains("has-zzz"), "a registered check's command, exit status and output are stored against the patch it ran on");
        var latest = w.RunCheck("t", "has-ok");
        File.WriteAllText(Path.Combine(wt, "result.txt"), "all ok, edited\n");
        var after = w.LatestCheck("t")!;
        Check(latest.PatchHash == h1 && after.PatchHash == h1 && !after.Fresh && w.Patch("t").Hash != h1, "changing the patch makes the earlier result stale");
        var rerun = w.RunCheck("t", "has-ok");
        Check(rerun.PatchHash != h1 && rerun.Fresh && w.LatestCheck("t")!.Fresh, "a rerun attaches to the new patch and is current");
        bool refused = false; try { w.RunCheck("t", "del"); } catch (InvalidOperationException e) { refused = e.Message.Contains("not a registered check"); }
        var inj = w.RunCheck("t", "inject");
        Console.WriteLine($"INFO inject: refused={refused} exit={inj.Exit} exists={File.Exists(Path.Combine(wt, "result.txt"))} out={inj.Output.Trim()}");
        Check(refused && File.Exists(Path.Combine(wt, "result.txt")), "only a registered check runs, and shell characters in its arguments are data: the file the injected text names is still there");
        var gen = w.RunCheck("t", "generate"); var gl = w.LatestCheck("t")!;
        Check(gen.Exit == 0 && File.Exists(Path.Combine(wt, "generated.txt")) && !gen.Fresh && gen.Mutated && !gl.Fresh && gen.Fresh == gl.Fresh, "a check that creates a file comes back stale from RunCheck itself, matching what LatestCheck reports");
    }

    // 9 · AH42 ------------------------------------------------------------------------------------------------------------------------------------
    private static void Integration(string d)
    {
        string repo = Repo(Path.Combine(d, "repo")); var w = new CodeWork(Path.Combine(d, "work"));
        File.WriteAllText(Path.Combine(repo, "notes.txt"), "owner notes\nowner's unrelated edit\n");
        string wt = w.StartTask(repo, "t"); File.WriteAllText(Path.Combine(wt, "app.txt"), "line one\nline two changed\n"); File.WriteAllText(Path.Combine(wt, "new.txt"), "added\n");
        var p = w.Preview("t", repo);
        Check(p.Applies && p.Patch.Text.Contains("line two changed") && p.Patch.Files.Count == 2 && p.OwnerChanges.Contains("notes.txt") && p.Overlap.Count == 0, "the owner sees the actual diff, that it applies cleanly, and which of their own changes are unrelated");
        var denied = w.Integrate("t", repo, p.Patch.Hash);
        Check(!denied.Applied && denied.Reason == "no_approval" && File.ReadAllText(Path.Combine(repo, "app.txt")) == "line one\nline two\n", "without the owner's decision nothing is applied");
        var ap = w.Request("integrate", "t", "apply " + p.Patch.Hash, repo, p.Patch.Hash, TimeSpan.FromHours(1)); w.Decide(ap.Id, true);
        var done = w.Integrate("t", repo, p.Patch.Hash); var twice = w.Integrate("t", repo, p.Patch.Hash);
        Check(done is { Applied: true, Already: false } && twice is { Applied: true, Already: true } && File.ReadAllText(Path.Combine(repo, "app.txt")).Contains("changed") && File.Exists(Path.Combine(repo, "new.txt")) && w.Events("t").Count(e => e.Kind == "integrated") == 1, "the accepted revision is applied once; a repeat is a no-op");
        Check(File.ReadAllText(Path.Combine(repo, "notes.txt")).Contains("unrelated edit") && G(repo, "log", "--oneline").Out.Trim().Split('\n').Length == 1, "the owner's unrelated edit is preserved and nothing was committed by integration");
        bool noPub = !w.Publish("t", repo, "x").Ok;
        var pa = w.Request("publish", "t", "commit " + p.Patch.Hash, repo, p.Patch.Hash, TimeSpan.FromHours(1)); w.Decide(pa.Id, true);
        var pub = w.Publish("t", repo, "Apply task t");
        Check(noPub && pub.Ok && G(repo, "log", "--oneline").Out.Trim().Split('\n').Length == 2 && G(repo, "status", "--porcelain").Out.Contains("notes.txt") && !G(repo, "show", "--stat", "HEAD").Out.Contains("notes.txt"), "publication needs its own approval and commits only the integrated files, leaving the owner's edit uncommitted");
        // a conflict is shown before the owner decides
        string repo2 = Repo(Path.Combine(d, "repo2")); var w2 = new CodeWork(Path.Combine(d, "work2"));
        string wt2 = w2.StartTask(repo2, "c"); File.WriteAllText(Path.Combine(wt2, "app.txt"), "line one\ntask edit\n");
        File.WriteAllText(Path.Combine(repo2, "app.txt"), "line one\nowner edit\n");
        var pc = w2.Preview("c", repo2);
        Check(!pc.Applies && pc.Conflict.Length > 0 && pc.Overlap.SequenceEqual(["app.txt"]), "a conflicting owner edit is shown before the decision, with the overlapping file named");
        // a patch changed after acceptance cannot ride on the old approval
        var a2 = w2.Request("integrate", "c", "apply " + pc.Patch.Hash, repo2, pc.Patch.Hash, TimeSpan.FromHours(1)); w2.Decide(a2.Id, true);
        File.WriteAllText(Path.Combine(wt2, "app.txt"), "line one\nother\n");
        Check(w2.Integrate("c", repo2, pc.Patch.Hash) is { Applied: false, Reason: "revision_changed" }, "a patch that changed after acceptance is refused");
    }

    // 10 · AH43 -----------------------------------------------------------------------------------------------------------------------------------
    private static async Task Mcp(string d)
    {
        Directory.CreateDirectory(d); string js = McpFixture(d); string schema = Path.Combine(d, "schema.json"), log = Path.Combine(d, "calls.log");
        File.WriteAllText(schema, """{"type":"object","properties":{"text":{"type":"string"}},"required":["text"]}"""); File.WriteAllText(log, "");
        var w = new CodeWork(Path.Combine(d, "work"));
        await using var mcp = await McpClient.Start(Node, [js, schema, log]);
        var tools = await mcp.ListTools();
        Check(tools.Count == 1 && tools[0].Name == "echo" && tools[0].InputSchema.Contains("text"), "the server's declared tools and schema are listed before anything is approved");
        var none = await w.CallTool(mcp, "fixture", "echo", """{"text":"hi"}""");
        Check(none is (false, "not_authorized", "") && File.ReadAllText(log) == "", "an unapproved tool is not called");
        w.GrantTool("fixture", "echo", CodeWork.SchemaHash(tools[0].InputSchema));
        var ok = await w.CallTool(mcp, "fixture", "echo", """{"text":"hi"}""");
        Check(ok is (true, "", "echo:hi") && File.ReadAllText(log).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length == 1, "a benign call succeeds while authorized");
        w.RevokeTool("fixture", "echo");
        Check((await w.CallTool(mcp, "fixture", "echo", """{"text":"x"}""")) is (false, "revoked", "") && File.ReadAllText(log).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length == 1, "after revocation the call is refused and the server sees nothing");
        w.GrantTool("fixture", "echo", CodeWork.SchemaHash(tools[0].InputSchema));
        File.WriteAllText(schema, """{"type":"object","properties":{"text":{"type":"string"},"path":{"type":"string"}},"required":["text"]}""");
        Check((await w.CallTool(mcp, "fixture", "echo", """{"text":"x"}""")) is (false, "schema_changed", "") && File.ReadAllText(log).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length == 1, "after the declared schema changes the old grant no longer applies");
        Check(w.Events().Count(e => e.Kind == "tool_refused") == 3 && w.Events().Any(e => e.Kind == "tool_called"), "grants, calls and refusals are recorded");
    }

    // 11 · AH44 -----------------------------------------------------------------------------------------------------------------------------------
    private static void Skills(string d)
    {
        string ch = Path.Combine(d, "claude-home"), xh = Path.Combine(d, "codex-home");
        Directory.CreateDirectory(Path.Combine(ch, "plugins", "cache", "fixture-market", "demo", "1.2.0", ".claude-plugin")); Directory.CreateDirectory(Path.Combine(ch, "plugins", "cache", "fixture-market", "demo", "1.2.0", "hooks"));
        File.WriteAllText(Path.Combine(ch, "plugins", "cache", "fixture-market", "demo", "1.2.0", ".claude-plugin", "plugin.json"), """{"name":"demo","version":"1.2.0"}""");
        File.WriteAllText(Path.Combine(ch, "plugins", "cache", "fixture-market", "demo", "1.2.0", "hooks", "hooks.json"), "{}");
        Directory.CreateDirectory(Path.Combine(ch, "skills", "lint")); File.WriteAllText(Path.Combine(ch, "skills", "lint", "SKILL.md"), "---\nname: lint\ndescription: lint it\nallowed-tools: Read, Grep\n---\nbody");
        Directory.CreateDirectory(Path.Combine(xh, "skills", "lint")); File.WriteAllText(Path.Combine(xh, "skills", "lint", "SKILL.md"), "---\nname: lint\ndescription: codex lint\n---\nbody");
        var c = Inventory.Scan("claude", ch); var x = Inventory.Scan("codex", xh);
        var demo = c.FirstOrDefault(e => e.Name == "demo"); var lint = c.FirstOrDefault(e => e.Name == "lint");
        Check(demo is { Kind: "plugin", Version: "1.2.0", Origin: "fixture-market" } && demo.Permissions.Contains("hooks") && lint is { Kind: "skill" } && lint.Permissions.Contains("Read, Grep"), "origin, version and declared permissions come from what the files say");
        Check(c.All(e => e.Runtime == "claude") && x.All(e => e.Runtime == "codex") && x.Count == 1 && x[0].Permissions.StartsWith("inherits"), "each runtime has its own inventory and a skill of the same name is two entries");
        var w = new CodeWork(Path.Combine(d, "work"));
        w.SetDisabled("projA", "claude", lint!.Id, true);
        Check(!w.Effective("projA", "claude", c.Concat(x)).Any(e => e.Id == lint.Id) && w.Effective("projB", "claude", c.Concat(x)).Any(e => e.Id == lint.Id) && w.Effective("projA", "codex", c.Concat(x)).Any(e => e.Name == "lint"), "disabling in one project removes it only there and only for that runtime");
        string real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        if (Directory.Exists(real)) { var live = Inventory.Scan("claude", real); Console.WriteLine($"INFO live claude inventory (read only): {live.Count(e => e.Kind == "plugin")} plugins, {live.Count(e => e.Kind == "skill")} skills"); Check(live.Count > 0 && live.All(e => e.Origin.Length > 0), "the installed Claude Code inventory can be read without changing anything"); }
    }

    // 12 · AH46 -----------------------------------------------------------------------------------------------------------------------------------
    private static async Task Control(string d)
    {
        string pipe = "agenthub-q-" + Guid.NewGuid().ToString("N")[..8]; int ran = 0; var gate = new ManualResetEventSlim(false);
        var t = DateTimeOffset.Parse("2026-11-21T10:00:00Z");
        await using var ch = new ControlChannel(pipe, "s3cret", (cmd, args) => { if (cmd == "slow") gate.Wait(5000); if (cmd == "approve") Interlocked.Increment(ref ran); return cmd + ":" + args; }, ["approve"], maxRequestBytes: 256, queueLimit: 3, privilegedPerWindow: 2, clock: () => t);
        ch.Start();
        Check(await ControlChannel.Send(pipe, "wrong n1 status") == "error unauthorized" && ch.Executed == 0, "a request without the token is refused and runs nothing");
        Check(await ControlChannel.Send(pipe, "s3cret n2 status hello") == "ok status:hello", "a valid request runs");
        Check(await ControlChannel.Send(pipe, "s3cret n3 status " + new string('x', 400)) == "error too_large" && ch.Counts["too_large"] == 1, "an oversize request is refused at the size cap");
        var first = await ControlChannel.Send(pipe, "s3cret n4 approve one"); var dup = await ControlChannel.Send(pipe, "s3cret n4 approve one");
        Check(first == "ok approve:one" && dup == "ok approve:one" && ran == 1 && ch.Counts["replayed"] == 1, "repeating a privileged command with the same nonce returns the first answer and runs once");
        await ControlChannel.Send(pipe, "s3cret n5 approve two");
        Check(await ControlChannel.Send(pipe, "s3cret n6 approve three") == "error rate_limited" && ran == 2, "a third privileged command inside the window is limited");
        t += TimeSpan.FromMinutes(2);
        Check(await ControlChannel.Send(pipe, "s3cret n7 approve four") == "ok approve:four", "the limit lifts when the window passes");
        var slow = Enumerable.Range(0, 6).Select(i => ControlChannel.Send(pipe, $"s3cret q{i} slow {i}")).ToList();
        await Task.Delay(1500);
        var busy = slow.Count(x => x.IsCompleted && x.Result == "error busy");
        gate.Set(); var all = await Task.WhenAll(slow);
        Check(busy == 3 && all.Count(r => r.StartsWith("ok")) == 3 && ch.Counts["busy"] == 3, "with the queue full the extra requests get an immediate busy answer and the rest complete");
    }

    // 13 · AH111 ----------------------------------------------------------------------------------------------------------------------------------
    private static async Task Permissions(string d)
    {
        string repo = Repo(Path.Combine(d, "repo")); var t = DateTimeOffset.Parse("2026-11-21T10:00:00Z"); var w = new CodeWork(Path.Combine(d, "work"), () => t);
        string wt = w.StartTask(repo, "t"); File.WriteAllText(Path.Combine(wt, "f.txt"), "change\n"); string h = w.Patch("t").Hash;
        string before = File.ReadAllText(Path.Combine(repo, "app.txt"));
        var declined = w.Request("integrate", "t", "apply " + h, repo, h, TimeSpan.FromHours(1)); w.Decide(declined.Id, false);
        Check(w.Integrate("t", repo, h) is { Applied: false, Reason: "declined" } && !File.Exists(Path.Combine(repo, "f.txt")), "a declined grant applies nothing");
        var revoked = w.Request("integrate", "t", "apply " + h, repo, h, TimeSpan.FromHours(1)); w.Decide(revoked.Id, true); w.Revoke(revoked.Id);
        Check(w.Integrate("t", repo, h) is { Applied: false, Reason: "revoked" } && !File.Exists(Path.Combine(repo, "f.txt")), "a revoked grant applies nothing");
        var stale = w.Request("integrate", "t", "apply " + h, repo, h, TimeSpan.FromMinutes(5)); w.Decide(stale.Id, true); t += TimeSpan.FromMinutes(6);
        Check(w.Integrate("t", repo, h) is { Applied: false, Reason: "expired" } && !File.Exists(Path.Combine(repo, "f.txt")), "an expired grant applies nothing");
        var ok = w.Request("integrate", "t", "apply " + h, repo, h, TimeSpan.FromMinutes(5)); w.Decide(ok.Id, true);
        Check(w.Integrate("t", repo, h).Applied && File.ReadAllText(Path.Combine(repo, "app.txt")) == before, "a current grant applies exactly the approved patch");
        string js = McpFixture(d); string schema = Path.Combine(d, "s.json"), log = Path.Combine(d, "m.log"); File.WriteAllText(schema, """{"type":"object"}"""); File.WriteAllText(log, "");
        await using var mcp = await McpClient.Start(Node, [js, schema, log]);
        await w.CallTool(mcp, "s", "echo", """{"text":"a"}"""); w.GrantTool("s", "echo", CodeWork.SchemaHash((await mcp.ListTools())[0].InputSchema)); w.RevokeTool("s", "echo");
        await w.CallTool(mcp, "s", "echo", """{"text":"b"}""");
        Check(mcp.CallsSent == 0 && File.ReadAllText(log) == "", "no tool call reached the server through an unapproved, then revoked, grant");
        Sandbox.ForceUnavailable = true; bool refused = false; try { w.RunWorker("t", "echo hi"); } catch (InvalidOperationException) { refused = true; } finally { Sandbox.ForceUnavailable = false; }
        Check(refused, "with the boundary off no worker command runs");
        var ev = w.Events("t");
        Check(ev.Count(e => e.Kind == "authorization_refused") == 3 && ev.Count(e => e.Kind == "approval_declined") == 1 && ev.Count(e => e.Kind == "approval_revoked") == 1 && ev.Count(e => e.Kind == "integrated") == 1 && ev.Where(e => e.Kind.StartsWith("approval_") && e.Kind != "approval_requested").All(e => e.Data.Contains("receipt")), "the stored receipts show every decision and exactly one effect");
    }

    // 14 · AH45 -----------------------------------------------------------------------------------------------------------------------------------
    private static async Task TwoRuntimes(string d)
    {
        string repo = Repo(Path.Combine(d, "repo")); string root = Path.Combine(d, "work"); var w = new CodeWork(root);
        w.RegisterCheck("has-ok", "findstr", ["/c:ok", "result.txt"]);
        string wt = w.StartTask(repo, "feat");
        var impl = CodeFixtures.Scripted("claude", d, w); var critic = CodeFixtures.Scripted("codex", d, w);
        var r1 = await impl.Run(w, "feat", "WRITE result.txt draft one", CancellationToken.None);
        var c1 = w.RunCheck("feat", "has-ok");
        var crit = await critic.Run(w, "feat", "WRITE critique.md result must say ok", CancellationToken.None); // the critique is a file in the task workspace
        File.Delete(Path.Combine(wt, "critique.md")); // read, then removed so it is not part of the change
        var r2 = await impl.Run(w, "feat", "WRITE result.txt revised ok", CancellationToken.None);
        var c2 = w.RunCheck("feat", "has-ok"); var final = w.Patch("feat");
        Check(c1.Exit != 0 && c1.PatchHash == r1.Revision && c2.Exit == 0 && c2.PatchHash == final.Hash && w.LatestCheck("feat")!.Fresh && crit.Session == "thr-fixture" && r2.Revision == final.Hash, "implement, critique, revise: each check is tied to the revision it ran on and only the last is current");
        var ap = w.Request("integrate", "feat", "apply " + final.Hash, repo, final.Hash, TimeSpan.FromHours(1)); w.Decide(ap.Id, true);
        // interrupt: intent recorded and approval spent, the change applied, the process dies before the record
        string tmp = Path.Combine(d, "p.patch"); File.WriteAllText(tmp, final.Text, new UTF8Encoding(false));
        w.Fault = s => s == "applied";
        bool died = false; try { w.Integrate("feat", repo, final.Hash); } catch (IOException) { died = true; }
        w.Fault = null;
        Check(died && File.ReadAllText(Path.Combine(repo, "result.txt")).Trim() == "revised ok", "the run is interrupted after the apply and before the record");
        var raw = new CodeWork(root); // relaunch
        var rec = raw.Integrate("feat", repo, final.Hash); var again = raw.Integrate("feat", repo, final.Hash);
        Check(rec is { Applied: true, Already: true } && again.Already && raw.Events("feat").Count(e => e.Kind == "integrated") == 1 && !File.Exists(Path.Combine(repo, "critique.md")), "after the restart recovery finds the change already in place and records exactly one integration");
    }

    // 15 · AH119 ----------------------------------------------------------------------------------------------------------------------------------
    private static void Matrix(string d)
    {
        Directory.CreateDirectory(d); var w = new CodeWork(Path.Combine(d, "work")); string profiles = Path.Combine(w.Root, "profiles");
        RuntimeInfo Probe(string name) => CliRuntime.Locate(name, null) is { } l ? new CliRuntime(name, l.Exe, l.Prefix, profiles).Discover() : CliRuntime.Missing(name, "not found on PATH or in the known install locations");
        var cl = Probe("claude"); var cx = Probe("codex");
        var rows = CapabilityMatrix.Rows(cl, cx, Sandbox.Status());
        File.WriteAllText(Path.Combine(d, "matrix.json"), JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
        Check(rows.Count == 7 && rows.All(r => r.Login.Length > 0 && r.DataSent.Length > 0 && r.Streaming.Length > 0 && r.Tools.Length > 0 && r.Cancellation.Length > 0 && r.Charging.Length > 0 && r.Status.Length > 0), "every runtime-and-platform row states login, data sent, streaming, tools, cancellation, charging and a status");
        Check(rows.Where(r => r.Platform is "macOS" or "Linux").All(r => r.Status.StartsWith("unavailable")) && rows.First(r => r.Runtime == "Codex").Status.Contains("sign-in:") && rows.First(r => r.Runtime == "Claude Code").Status.Contains("isolated dispatch:"), "discovery, sign-in and isolated dispatch are reported separately, and anything not run here says unavailable");
        Console.WriteLine("INFO matrix written to " + Path.Combine(d, "matrix.json"));
    }

    /// <summary>Live: both installed runtimes through the same boundary with their private profiles. No sign-in is copied in, so a dispatch is expected to be refused, and that is the evidence.</summary>
    public static async Task Live(string d)
    {
        var w = new CodeWork(Path.Combine(d, "work")); string repo = Repo(Path.Combine(d, "repo")); w.StartTask(repo, "live");
        foreach (var name in new[] { "claude", "codex" })
        {
            var l = CliRuntime.Locate(name, null); if (l == null) { Console.WriteLine($"LIVE {name}: not found"); continue; }
            var rt = new CliRuntime(name, l.Value.Exe, l.Value.Prefix, Path.Combine(w.Root, "profiles")); var i = rt.Discover();
            Console.WriteLine($"LIVE {name}: {l.Value.Exe} · {i.Version} · capabilities [{string.Join(", ", i.Capabilities)}] · missing [{string.Join(", ", i.MissingCapabilities)}] · sign-in {i.SignIn} · isolation {i.Isolation} · dispatch {i.DispatchState}");
            try { await rt.Run(w, "live", "Create hello.txt containing ok.", CancellationToken.None); Console.WriteLine($"LIVE {name}: dispatched"); }
            catch (RuntimeRefused e) { Console.WriteLine($"LIVE {name}: refused ({e.Code}): {e.Message}"); }
        }
    }
}
