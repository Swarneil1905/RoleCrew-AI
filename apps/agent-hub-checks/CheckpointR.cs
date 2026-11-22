using System.Text;
using LocalMind.AgentHub;
using LocalMind.AgentHub.Core;

/// <summary>Day 7 review corrections: isolated runtime launch, the owner workflow in the window, destination and content binding, and the code ledger in the workspace lifecycle.</summary>
internal static class CheckpointR
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Console.WriteLine($"PASS {message}");
    }
    private static (int Exit, string Out) G(string dir, params string[] a) => CodeWork.Git(dir, a);
    private static Task Until(Func<bool> f, int ms = 30000, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(f))] string? what = null) => CheckpointJ.Until(f, ms, what);
    private static int Logs(CodeWork w) { string d = Path.Combine(w.Root, "profiles"); return Directory.Exists(d) ? Directory.EnumerateFiles(d, "*.out", SearchOption.AllDirectories).Count() : 0; }

    public static async Task Run(string dir)
    {
        Directory.CreateDirectory(dir);
        await LaunchPolicy(Path.Combine(dir, "launch"));
        await Binding(Path.Combine(dir, "bind"));
        await Window(Path.Combine(dir, "window"));
    }

    // 1 · runtime launch -------------------------------------------------------------------------------------------------------------------------
    private static async Task LaunchPolicy(string d)
    {
        var w = new CodeWork(Path.Combine(d, "work")); string repo = CodeFixtures.Repo(Path.Combine(d, "repo"));
        string secret = Path.Combine(d, "outside-secret.txt"); File.WriteAllText(secret, "synthetic unrelated file\n");
        Environment.SetEnvironmentVariable("AGENTHUB_CANARY", "owner-secret-value");
        try
        {
            var rt = CodeFixtures.Scripted("claude", d, w); w.StartTask(repo, "t");
            var r = await rt.Run(w, "t", $"SHOWENV env.txt\nPEEK peek.txt {secret}\nWRITE ok.txt ok", CancellationToken.None);
            string env = File.ReadAllText(Path.Combine(w.TaskPath("t"), "env.txt")), peek = File.ReadAllText(Path.Combine(w.TaskPath("t"), "peek.txt"));
            Check(r.Outcome == "completed" && !env.Contains("owner-secret-value") && env.Contains("profile=" + Path.Combine(w.Root, "profiles", "claude", "home")), "a runtime launched through the boundary sees a private profile folder and none of the owner's own environment");
            Check(!peek.Contains("synthetic") && peek.Contains("denied"), "the same launch cannot read an unrelated file outside its workspace");
            var a = rt.LastArgs.ToList(); int at = a.IndexOf("--allowedTools");
            Check(a.Skip(at + 1).Take(3).SequenceEqual(["Read", "Write", "Edit"]) && a.Contains("--strict-mcp-config") && a.Contains("--disallowedTools") && a.Contains("Bash") && !a.Contains("--plugin-dir"), "the project's tool list is applied at launch, with user MCP servers off and no plugins unless the project enables them");
            // plugin policy: enabled plugins are passed, a project-disabled one is not
            string home = Path.Combine(d, "home"); string P(string n) { string root = Path.Combine(home, "plugins", "cache", "m", n, "1.0", ".claude-plugin"); Directory.CreateDirectory(root); File.WriteAllText(Path.Combine(root, "plugin.json"), $"{{\"name\":\"{n}\",\"version\":\"1.0\"}}"); return Path.GetDirectoryName(root)!; }
            string keep = P("keep"), drop = P("drop");
            var inv = Inventory.Scan("claude", home); w.SetDisabled("projA", "claude", "claude:plugin:drop", true);
            var pol = w.PolicyFor("projA", "claude", inv); w.StartTask(repo, "t2");
            await rt.Run(w, "t2", "WRITE p.txt ok", CancellationToken.None, pol);
            var a2 = rt.LastArgs.ToList();
            Check(a2.Contains("--plugin-dir") && a2.Contains(keep) && !a2.Contains(drop), "a plugin the project disabled is not passed to the runtime, and an enabled one is");
            // isolation off: nothing starts
            int before = Logs(w); w.StartTask(repo, "t3"); string head = G(repo, "rev-parse", "HEAD").Out;
            Sandbox.ForceUnavailable = true;
            string code = "", detail = "";
            try { var cold = CodeFixtures.Scripted("claude", Path.Combine(d, "cold"), w); var i = cold.Discover(); detail = i.DispatchState; await cold.Run(w, "t3", "WRITE x.txt x", CancellationToken.None); } catch (RuntimeRefused e) { code = e.Code; }
            finally { Sandbox.ForceUnavailable = false; }
            Check(code == "isolation_unavailable" && detail.Contains("isolation") && Logs(w) == before && w.Patch("t3").Files.Count == 0, "with the boundary unavailable the state says so and no process is started, not even a discovery probe");
            // not signed in: discovery succeeds, dispatch is refused, nothing starts
            var out2 = CodeFixtures.Scripted("claude", Path.Combine(d, "signedout"), w, signedIn: false); var info = out2.Discover(); int logs = Logs(w); code = "";
            try { await out2.Run(w, "t3", "WRITE x.txt x", CancellationToken.None); } catch (RuntimeRefused e) { code = e.Code; }
            Check(info.Found && info.Identified && !info.SignedIn && code == "not_signed_in" && Logs(w) == logs && w.Patch("t3").Files.Count == 0, "a runtime that is found but not signed in is refused before it starts, and the three states are reported apart");
        }
        finally { Environment.SetEnvironmentVariable("AGENTHUB_CANARY", null); }
    }

    // 3 · destination and content binding ------------------------------------------------------------------------------------------------------
    private static async Task Binding(string d)
    {
        await Task.CompletedTask;
        string root = Path.Combine(d, "work"); var w = new CodeWork(root);
        string a = CodeFixtures.Repo(Path.Combine(d, "A")), b = CodeFixtures.Repo(Path.Combine(d, "B"));
        string wt = w.StartTask(a, "t"); File.WriteAllText(Path.Combine(wt, "app.txt"), "line one\nline two changed\n"); File.WriteAllText(Path.Combine(wt, "added.txt"), "added\n");
        string h = w.Patch("t").Hash; string notesA = "owner notes\nowner edit A\n"; File.WriteAllText(Path.Combine(a, "notes.txt"), notesA);

        // the spend of the approval and the record of the intent are one write
        var ap = w.Request("integrate", "t", "apply " + h, a, h, TimeSpan.FromHours(1)); w.Decide(ap.Id, true);
        Check(w.ApprovalFor("t", h, a).Approved && !w.ApprovalFor("t", h, b).Approved, "an approval counts only for the revision and destination it names");
        File.WriteAllText(Path.Combine(wt, "added.txt"), "added again\n"); string h2 = w.Patch("t").Hash;
        var moved = w.ApprovalFor("t", h2, a);
        File.WriteAllText(Path.Combine(wt, "added.txt"), "added\n");
        Check(!moved.Approved && moved.Note.Contains("patch changed") && w.ApprovalFor("t", h, a).Approved, "after the patch changes the old approval no longer enables Apply, and says why");
        w.Fault = s => s == "intent"; bool threw = false;
        try { w.Integrate("t", a, h); } catch (IOException) { threw = true; }
        w.Fault = null;
        Check(threw && w.Get(ap.Id)!.State == "approved" && !w.Events("t").Any(e => e.Kind is "integration_intent" or "approval_used") && File.ReadAllText(Path.Combine(a, "app.txt")) == "line one\nline two\n", "a failure while recording the intent rolls the approval back with it: still approved, nothing recorded, nothing applied");
        Check(w.Integrate("t", b, h) is { Applied: false, Reason: "no_approval" } && !File.Exists(Path.Combine(b, "added.txt")), "an approval for one destination does not authorize another");
        Check(w.Integrate("t", a, h).Applied, "the same approval still works for the destination it named");

        // every return and recovery path compares the stored destination, across a restart
        var again = new CodeWork(root);
        var other = again.Integrate("t", b, h); var same = again.Integrate("t", a, h);
        Check(other is { Applied: false, Reason: "different_destination" } && !File.Exists(Path.Combine(b, "added.txt")) && same is { Applied: true, Already: true } && again.Events("t").Count(e => e.Kind == "integrated") == 1, "after a restart, a repeat for another destination is refused and a repeat for the stored one returns the receipt");
        Check(again.Publish("t", b, "x") is { Ok: false, Detail: "different_destination" } && G(b, "log", "--oneline").Out.Trim().Split('\n').Length == 1, "publication to another destination is refused");

        // content: an owner edit between integration and publication
        File.AppendAllText(Path.Combine(a, "app.txt"), "owner's later edit\n");
        var pa = again.Request("publish", "t", "commit " + h, a, h, TimeSpan.FromHours(1)); again.Decide(pa.Id, true);
        var refused = again.Publish("t", a, "Apply t");
        Check(refused.Detail.StartsWith("owner_edit_since_integration") && refused.Detail.Contains("app.txt") && File.ReadAllText(Path.Combine(a, "app.txt")).Contains("later edit") && G(a, "log", "--oneline").Out.Trim().Split('\n').Length == 1 && again.Get(pa.Id)!.State == "approved", "an edit to an integrated file after acceptance stops the commit, is left exactly as it is, and does not spend the approval");
        File.WriteAllText(Path.Combine(a, "app.txt"), "line one\nline two changed\n"); // the owner puts it back
        var done = again.Publish("t", a, "Apply t");
        string shown = G(a, "show", "--stat", "--format=", "HEAD").Out;
        Check(done.Ok && shown.Contains("app.txt") && shown.Contains("added.txt") && !shown.Contains("notes.txt") && File.ReadAllText(Path.Combine(a, "notes.txt")) == notesA && G(a, "status", "--porcelain").Out.Contains("notes.txt"), "with the integrated files as accepted the commit holds only them, and the owner's other edit stays uncommitted");
    }

    // 2 · the owner workflow in the window, and the ledger in the workspace lifecycle ----------------------------------------------------------
    private static async Task Window(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        string repo = CodeFixtures.Repo(Path.Combine(folder, "repo")); File.WriteAllText(Path.Combine(repo, "notes.txt"), "owner notes\nowner edit\n");
        string fx = Path.Combine(folder, "fixtures");
        string claude = CodeFixtures.Runtime(fx, "claude"), codex = CodeFixtures.Runtime(fx, "codex");
        HubViewModel NewHub() { var h = CheckpointK.NewHub(b.W, Path.Combine(folder, "layouts")); h.Drafts = new DraftStore(Path.Combine(folder, "drafts")); return h; }
        var hub = NewHub();
        await hub.OpenAsync(b.Db, "Alpha");
        await Until(() => hub.CanWrite);
        await hub.ShowCodeCommand.RunAsync();
        Check(hub.FooterText == "No code tasks in this workspace yet." && hub.NextRunText.Contains("Not checked"), "with no code task the footer says so for code tasks, and the next run says it has not been checked");
        await hub.DiscoverRuntimesCommand.RunAsync(); // the real runtimes on this machine: signed out in their private profiles
        Check(hub.ClaudeStatus.Contains("claude.exe") && hub.ClaudeStatus.Contains("not signed in") && hub.ClaudeStatus.Contains("Next step") && hub.ClaudeStatus.Contains("auth login") && hub.ClaudeStatus.Contains("choose a fixture runtime") && !hub.ClaudeStatus.Contains("FIXTURE") && hub.NextRunText.Contains("cannot start"), "a signed-out real runtime gets a next step to sign in to the private profile, kept apart from the option of testing with a fixture");
        hub.ClaudePath = claude; hub.CodexPath = codex;
        Check(!hub.ClaudeStatus.Contains("claude.exe") && hub.ClaudeStatus.Contains("path changed") && hub.CodexStatus.Contains("path changed") && hub.NextRunText.Contains("Not checked"), "after the executable paths change, the old description of the real binaries is gone and the window says the new path is unchecked");
        await hub.DiscoverRuntimesCommand.RunAsync();
        Check(hub.ClaudeStatus.Contains("FIXTURE claude") && hub.ClaudeStatus.Contains("fixture-claude") && hub.ClaudeStatus.Contains("signed in") && hub.ClaudeStatus.Contains("Isolation: enforced") && hub.ClaudeStatus.Contains("Isolated dispatch: ready") && hub.CodexStatus.Contains("fixture-codex") && hub.NextRunText.Contains("FIXTURE claude") && hub.NextRunText.Contains("nothing is charged"), "the window reports discovery, sign-in, isolation and dispatch for each runtime, naming the fixture as a fixture");
        hub.CodeCheckReg = "has-ok = findstr /c:ok result.txt"; await hub.RegisterCheckCommand.RunAsync();
        Check(hub.CodeChecks.Count == 1 && !hub.AssignCodeCommand.CanExecute(null), "a check is registered as a program and arguments, and a task cannot be assigned without a repository, title and instructions");
        hub.CodeRepo = repo; hub.CodeTitle = "Add the result"; hub.CodePrompt = "WRITE result.txt draft one";
        Check(hub.AssignCodeCommand.CanExecute(null), "the assign button enables when the fields are filled");
        await hub.AssignCodeCommand.RunAsync();
        await Until(() => hub.CodeTasks.Count == 1 && hub.CodePatchText.StartsWith("Revision "));
        string rev1 = hub.CodePatchText.Split(' ')[1];
        Check(hub.CodePatchText.Contains("result.txt") && hub.CodePatchText.Contains("draft one") && hub.CodeStatus.Contains("completed") && hub.CodeTasks[0].Label.Contains("FIXTURE claude: completed") && hub.CodeIdentityText.Contains("FIXTURE") && hub.FooterText.Contains("1 code task(s)") && !hub.FooterText.Contains("No tasks in this workspace"), "assigning runs the runtime in the boundary; the window shows the exact patch, the run outcome, that it was a fixture, and a footer that counts the code task");
        Check(hub.ApproveCodeCommand.CanExecute(null) && !hub.ApplyCodeCommand.CanExecute(null), "before the first approval Apply is disabled and Approve is enabled");
        await hub.RunCodeCheckCommand.RunAsync();
        await Until(() => hub.CodeCheckText.Contains("exit 1"));
        Check(hub.CodeCheckText.Contains("Current for the patch shown"), "the check result is shown with its exit status and whether it still matches the patch");
        await hub.ApplyCodeCommand.RunAsync();
        Check(!File.Exists(Path.Combine(repo, "result.txt")), "applying without approval is not possible and changes nothing");
        hub.CodeRevisionText = "WRITE result.txt revised ok"; hub.CodeRuntimePick = 1;
        await hub.ReviseCodeCommand.RunAsync();
        await Until(() => hub.CodePatchText.Contains("revised ok"));
        string rev2 = hub.CodePatchText.Split(' ')[1];
        Check(rev1 != rev2 && hub.CodeCheckText.Contains("STALE") && hub.CodeTasks[0].Label.Contains("codex"), "a revision (by the second runtime) makes a new revision and the earlier check result is shown as stale");
        await hub.RunCodeCheckCommand.RunAsync();
        await Until(() => hub.CodeCheckText.Contains("exit 0") && hub.CodeCheckText.Contains("Current for the patch shown"));
        await hub.ApproveCodeCommand.RunAsync();
        Check(hub.ApplyCodeCommand.CanExecute(null) && !hub.ApproveCodeCommand.CanExecute(null) && hub.CodeTasks[0].Label.Contains("approved") && hub.CodeApprovalText.StartsWith("Approved until"), "once the exact revision is approved Apply is enabled, Approve is not, and the row says approved");
        Check(hub.CodeStatus.Contains("Approved") && hub.CodeStatus.Contains(rev2) && hub.CodeApprovalText.Contains("apply") && hub.CodeApprovalText.Contains("approved"), "the owner approves that exact revision and the window shows the approved action");
        await hub.ApplyCodeCommand.RunAsync();
        await Until(() => hub.CodePreviewText.StartsWith("integrated"));
        Check(File.ReadAllText(Path.Combine(repo, "result.txt")).Trim() == "revised ok" && !File.ReadAllText(Path.Combine(repo, "result.txt")).Contains("draft") && File.ReadAllText(Path.Combine(repo, "notes.txt")).Contains("owner edit") && G(repo, "log", "--oneline").Out.Trim().Split('\n').Length == 1, "applying puts the approved revision in the repository once, leaves the owner's edit, and commits nothing");
        string ledger = Path.Combine(Path.GetDirectoryName(b.Db)!, "code", "codework.db");
        Check(File.Exists(ledger), "the ledger is inside the workspace folder");
        await hub.ReleaseWriteLockAsync();

        // a restart recovers the receipt
        var again = NewHub(); await again.OpenAsync(b.Db, "Alpha"); await Until(() => again.CanWrite);
        await again.ShowCodeCommand.RunAsync();
        await Until(() => again.CodeTasks.Count == 1 && again.CodePreviewText.StartsWith("integrated"));
        Check(again.CodeTasks[0].Label.Contains("integrated " + rev2[..12]) && again.CodeLedgerText.Contains("integrated") && !again.ApplyCodeCommand.CanExecute(null), "after a restart the window shows the integration receipt for the exact revision, and it cannot be applied again");
        await again.PublishCodeCommand.RunAsync();
        await Until(() => again.CodeStatus.Contains("Committed locally"));
        Check(G(repo, "log", "--oneline").Out.Trim().Split('\n').Length == 2 && !G(repo, "show", "--stat", "--format=", "HEAD").Out.Contains("notes.txt"), "the separate commit step commits only the integrated file");

        // ledger lifecycle: export includes it, restore reads it, erase removes it and the worktrees
        string export = Path.Combine(folder, "export");
        var m = Portability.Export(b.Db, export);
        Check(m.Files.Any(f => f.Path == "code/codework.db"), "an export lists the code ledger with its hash");
        var restored = Portability.Restore(export, Path.Combine(folder, "restored"), () => "restored-ws");
        var rw = new CodeWork(Path.Combine(Path.GetDirectoryName(restored.DatabasePath)!, "code")); var sum = rw.Summaries();
        Check(sum.Count == 1 && sum[0].Integrated && sum[0].Published && rw.Events().Any(e => e.Kind == "integrated" && e.Data.Contains(rev2)), "a restored workspace's ledger still holds the receipt for the integrated revision");
        // a second, unfinished task so erase has a worktree to remove
        var live = new CodeWork(Path.Combine(Path.GetDirectoryName(b.Db)!, "code")); live.StartTask(repo, "open-task");
        Check(G(repo, "worktree", "list", "--porcelain").Out.Contains("open-task"), "an open task has a worktree in the repository");
        var rep = Portability.Erase(b.Db);
        Check(!Directory.Exists(Path.Combine(Path.GetDirectoryName(b.Db)!, "code")) && !G(repo, "worktree", "list", "--porcelain").Out.Contains("open-task") && G(repo, "branch", "--list", "agenthub/*").Out.Trim() == "" && File.ReadAllText(Path.Combine(repo, "result.txt")).Contains("revised") && rep.Removed.Contains("code ledger"), "erasing the workspace removes the ledger, the open task's worktree and branch, and leaves what was committed");
        Check(rep.ExternalCopies.Any(c => c.Contains("keep anything that was integrated")), "the erase report says the repository keeps what was integrated or published");
        _ = codex;
    }
}
