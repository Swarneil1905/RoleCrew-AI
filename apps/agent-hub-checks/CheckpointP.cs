using System.Text;
using LocalMind.AgentHub;
using LocalMind.AgentHub.Core;
using Microsoft.Data.Sqlite;

/// <summary>Day 7 · the seven corrections from the Day 6 review, each with its focused regression.</summary>
internal static class CheckpointP
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Console.WriteLine($"PASS {message}");
    }
    private static T One<T>(string db, string sql) => CheckpointJ.One<T>(db, sql);
    private static Task Until(Func<bool> f, int ms = 30000, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(f))] string? what = null) => CheckpointJ.Until(f, ms, what);
    private static string C() => CheckpointJ.C();
    private static void Sql(string db, string sql) => CheckpointN.Sql(db, sql);

    private static HubViewModel Hub(WorkerClient w, string folder)
    {
        var hub = CheckpointK.NewHub(w, Path.Combine(folder, "layouts"));
        hub.Drafts = new DraftStore(Path.Combine(folder, "drafts"));
        return hub;
    }

    public static async Task Run(string dir)
    {
        Directory.CreateDirectory(dir);
        await Inspector(Path.Combine(dir, "inspector"));
        await EraseCaches(Path.Combine(dir, "erase"));
        await Retry(Path.Combine(dir, "retry"));
        await ReplayStop(Path.Combine(dir, "replay"));
        await Citations(Path.Combine(dir, "citations"));
        await Snapshot(Path.Combine(dir, "snapshot"));
        await Signals(Path.Combine(dir, "signals"));
    }

    // 1 · the inspector follows the composer ------------------------------------------------------------------------------------------------------
    private static async Task Inspector(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        await CheckpointI.LocalTeam(b);
        b.Task("A", "a");
        var beta = await b.W.CreateWorkspaceAsync(Path.Combine(folder, "beta"), "Beta");
        await b.W.CreateTaskAsync(beta.DatabasePath, C(), beta.ProjectId, "B", "b");
        Sql(b.Db, "INSERT INTO projects VALUES('p2','Second')");
        var hub = Hub(b.W, folder);
        await hub.OpenAsync(b.Db, "Alpha");
        await Until(() => hub.CanWrite && hub.Tasks.Count == 1);
        hub.SelectedTask = hub.Tasks[0];
        await hub.ShowTeamCommand.RunAsync();
        await hub.AttachImageAsync("alpha-secret.png", CheckpointN.Png(30, 30, "alpha"));
        await hub.InspectAttachmentCommand.RunAsync(hub.Attachments[0]);
        bool open = hub.HasImageInspect && hub.ImageInspectText.Contains("alpha-secret.png");
        string hash = hub.Attachments[0].Image.Hash;
        await hub.OpenAsync(beta.DatabasePath, "Beta");
        await Until(() => hub.ProjectHeading == "Atlas" || hub.Tasks.Any(t => t.Title == "B"));
        Check(open && !hub.HasImageInspect && hub.InspectedAttachment == null && hub.InspectedBitmap == null && !hub.ImageInspectText.Contains("alpha-secret") && !hub.ImageInspectText.Contains(hash[..12]) && hub.Attachments.Count == 0,
              "opening another workspace with an image under inspection closes the inspector: no filename, hash or bitmap of the first workspace remains");
        await hub.OpenAsync(b.Db, "Alpha");
        await Until(() => hub.CanWrite && hub.Tasks.Any(t => t.Title == "A"));
        await hub.ShowTeamCommand.RunAsync();
        await hub.AttachImageAsync("project-one.png", CheckpointN.Png(31, 31, "p1"));
        await hub.InspectAttachmentCommand.RunAsync(hub.Attachments[0]);
        hub.SelectedProject = hub.Projects.Single(p => p.Name == "Second");
        await Until(() => hub.ProjectHeading == "Second");
        Check(!hub.HasImageInspect && hub.ImageInspectText == "" && hub.InspectedBitmap == null, "switching projects closes the inspector, its text and its confirmations");
        await hub.ReleaseWriteLockAsync();
    }

    // 2 · erase reaches this window's draft caches, for that workspace only ---------------------------------------------------------------------------
    private static async Task EraseCaches(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        await CheckpointI.LocalTeam(b);
        b.Task("One", "a");
        var two = await b.W.CreateWorkspaceAsync(Path.Combine(folder, "two"), "Two");
        await b.W.CreateTaskAsync(two.DatabasePath, C(), two.ProjectId, "Two task", "b");
        var hub = Hub(b.W, folder);
        string drafts = Path.Combine(folder, "drafts");
        async Task Draft(string db, string name, string text)
        {
            await hub.OpenAsync(db, "x");
            await Until(() => hub.CanWrite && hub.Tasks.Count == 1);
            hub.SelectedTask = hub.Tasks[0];
            await hub.ShowTeamCommand.RunAsync();
            hub.InstructionText = text;
            await hub.AttachImageAsync(name, CheckpointN.Png(20, 20, name));
        }
        await Draft(two.DatabasePath, "two.png", "draft two");
        await Draft(b.Db, "one.png", "draft one");
        string key1 = One<string>(b.Db, "SELECT id FROM workspace"), key2 = One<string>(two.DatabasePath, "SELECT id FROM workspace");
        var store = new DraftStore(drafts);
        bool before = store.Load(key1).Composer.Count == 1 && Directory.EnumerateFiles(drafts, "*", SearchOption.AllDirectories).Count() == 4 && Contains(drafts, "PIXELS-one.png") && Contains(drafts, "PIXELS-two.png");

        // The confirmation belongs to the workspace it was asked about.
        hub.ConfirmErase = async _ => { await hub.OpenAsync(two.DatabasePath, "Two"); return true; };
        await hub.EraseWorkspaceCommand.RunAsync();
        bool refused = File.Exists(b.Db) && hub.Notice != null && hub.Notice.Contains("nothing was erased");
        await hub.OpenAsync(b.Db, "One");
        await Until(() => hub.CanWrite && hub.Tasks.Count == 1);

        // A cache that cannot be removed is reported, not hidden.
        string blob = Directory.EnumerateFiles(Path.Combine(drafts, Directory.GetDirectories(drafts, "*.blobs").First(d => Directory.GetFiles(d).Any(f => File.ReadAllBytes(f).AsSpan().IndexOf("PIXELS-one.png"u8) >= 0)))).Single();
        using (var held = new FileStream(blob, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            hub.ConfirmErase = _ => Task.FromResult(true);
            hub.SelectedTask = hub.Tasks[0];
            await hub.EraseWorkspaceCommand.RunAsync();
            await Until(() => !File.Exists(b.Db));
        }
        string status = hub.DataStatus;
        Check(before && refused && status.Contains("COULD NOT REMOVE") && File.Exists(blob), "erasing reports a draft attachment copy it could not remove, and names where to delete it");
        // With nothing holding the file, the second workspace's erase leaves the first untouched.
        var hub2 = Hub(new WorkerClient(new FakeWorker("erase-2", new MemoryVault())), folder);
        File.Delete(blob);
        await hub2.OpenWorkspaceFolderAsync(Path.GetDirectoryName(two.DatabasePath)!);
        await Until(() => hub2.CanWrite && hub2.Tasks.Count == 1);
        hub2.SelectedTask = hub2.Tasks[0];
        await hub2.ShowTeamCommand.RunAsync();
        hub2.ConfirmErase = _ => Task.FromResult(true);
        await hub2.EraseWorkspaceCommand.RunAsync();
        await Until(() => !File.Exists(two.DatabasePath));
        Check(!Contains(drafts, "PIXELS-two.png") && store.Load(key2).Composer.Count == 0 && !Contains(drafts, key2) && hub2.DataStatus.Contains("removed"),
              "erasing a workspace removes its draft file and attachment bytes from this window's store, and only its own");
        await hub.ReleaseWriteLockAsync();
    }

    private static bool Contains(string folder, string marker) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any(f => Encoding.Latin1.GetString(File.ReadAllBytes(f)).Contains(marker, StringComparison.Ordinal) || Path.GetFileName(f).Contains(marker));

    // 3 · a retry is repeatable and the original charge can still be settled -------------------------------------------------------------------------
    private static async Task Retry(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        await CheckpointI.CloudTeam(b, answer: r => new(200, ContentType: "text/event-stream", Chunks: ScriptedServer.Sse(r.Model, "Vendor", "Partial draft that never finishes", 40, 25), DropAfter: 2, DelayMs: 20));
        string task = b.Task("Retry me", "Write it");
        var first = await b.Settled((await b.W.DispatchAsync(b.Db, C(), task, "builder")).Id);
        var held = Team.Read(b.Db, b.Project).Budget;
        b.Gateway.Handle = r => r.Path == "/chat/completions" ? new(200, ContentType: "text/event-stream", Chunks: ScriptedServer.Sse(r.Model, "Vendor", "A complete draft", 1000, 200)) : ScriptedServer.ModelList(("vendor/model-x", true));
        string cmd = C();
        b.Fake.AfterHandle = r => r.Op == "resolveAttempt" ? throw new WorkerException(new("outcome_unknown", "The answer was lost.", "Repeat it.")) : Task.CompletedTask;
        try { await b.W.ResolveAttemptAsync(b.Db, cmd, first.Id, "retry"); } catch (WorkerException) { }
        b.Fake.AfterHandle = null;
        var replacement = RunEngine.ForTask(b.Db, task).Single(a => a.RetryOf == first.Id);
        var again = await b.W.ResolveAttemptAsync(b.Db, cmd, first.Id, "retry");
        await b.Fake.RestartAsync();
        var afterRestart = await b.W.ResolveAttemptAsync(b.Db, cmd, first.Id, "retry");
        await b.Settled(replacement.Id);
        int requests = b.Gateway.Requests;
        Check(again.Duplicate && afterRestart.Duplicate && RunEngine.ForTask(b.Db, task).Count(a => a.RetryOf == first.Id) == 1 && One<string>(b.Db, $"SELECT note FROM reconciliations WHERE attempt_id='{first.Id}'").Contains(replacement.Id[..8]),
              "repeating the retry command after a lost acknowledgment and after a restart returns the first result, starts nothing, and keeps the old-to-new relationship");

        double newCost = RunEngine.Get(b.Db, replacement.Id).Cost!.Value;
        var mid = Team.Read(b.Db, b.Project).Budget;
        var diagMid = RunDiagnostics.Build(b.Db).Counters;
        Check(mid.UnknownUsage == 1 && mid.Reserved > 0 && Math.Abs(diagMid.Reserved - mid.Reserved) < 1e-12, "while the original charge is unknown its reservation stays, and diagnostics show the same reserved amount as the budget");
        var settled = await b.W.ResolveAttemptAsync(b.Db, C(), first.Id, "confirm", 0.004);
        var repeat = await b.W.ResolveAttemptAsync(b.Db, C(), first.Id, "confirm", 0.004);
        var other = await WorkerOutcome(() => b.W.ResolveAttemptAsync(b.Db, C(), first.Id, "confirm", 0.009));
        var end = Team.Read(b.Db, b.Project).Budget;
        var diagEnd = RunDiagnostics.Build(b.Db).Counters;
        Check(settled.Detail!.Contains("settled") && repeat.Detail == "already recorded" && other == "already_resolved" && Math.Abs(end.Spent - (newCost + 0.004)) < 1e-9 && end.Reserved == 0 && end.UnknownUsage == 0
              && Math.Abs(diagEnd.Reserved - end.Reserved) < 1e-12 && b.Gateway.Requests == requests && RunEngine.Get(b.Db, first.Id).Cost == 0.004,
              "a later receipt settles the original attempt's charge once, each attempt keeps its own charge, the budget and diagnostics agree, and no request is sent");
        var row = new AttemptRow(RunEngine.Get(b.Db, first.Id) with { Cost = null, Status = "abandoned" }, "x");
        Check(row.CanRecordCharge, "the window offers Record charge for an abandoned attempt whose charge is unknown");
    }

    private static async Task<string> WorkerOutcome(Func<Task> act)
    {
        try { await act(); return "ok"; } catch (WorkerException e) { return e.Error.Code; }
    }

    // 4 · replay stops at the last state it understands -------------------------------------------------------------------------------------------------
    private static async Task ReplayStop(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        string alpha = b.Task("Alpha", "x");
        long created = One<long>(b.Db, "SELECT max(seq) FROM events");
        await b.W.UpdateTaskAsync(b.Db, C(), alpha, 0, title: "Alpha renamed");
        long renamed = One<long>(b.Db, "SELECT max(seq) FROM events");
        Sql(b.Db, "INSERT INTO tasks(id,project_id,title,status,created_at,revision) VALUES('legacy','" + b.Project + "','Legacy task','open','2000-01-01',0)");
        foreach (var (kind, schema) in new[] { ("task_purge", 3), ("zz_unknown", 3) })
        {
            string dir = Path.Combine(folder, kind);
            Directory.CreateDirectory(dir);
            using (var src = ProjectStore.OpenRead(b.Db))
            using (var dst = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(dir, "agenthub.db"), Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString())) { dst.Open(); src.BackupDatabase(dst); }
            string db = Path.Combine(dir, "agenthub.db");
            Sql(db, $"INSERT INTO events(command_id,task_id,kind,detail,created_at,event_schema) VALUES('stop-{kind}','{alpha}','{kind}','{{\"irreversible\":true}}','2099-01-01',{schema})");
            long stop = One<long>(db, "SELECT max(seq) FROM events");
            Sql(db, "INSERT INTO tasks(id,project_id,title,status,created_at,revision) VALUES('late','" + b.Project + "','Created after the stop','open','2099-01-02',0)");
            Sql(db, $"INSERT INTO events(command_id,task_id,kind,detail,created_at,event_schema) VALUES('late-1','late','task_created','{{\"id\":\"late\",\"detail\":\"title=Created after the stop\"}}','2099-01-02',2)");
            Sql(db, $"INSERT INTO events(command_id,task_id,kind,detail,created_at,event_schema) VALUES('late-2','{alpha}','task_updated','{{\"id\":\"{alpha}\",\"detail\":\"title=Renamed after the stop\"}}','2099-01-03',2)");
            var end = Replay.StateAt(db, b.Project, long.MaxValue);
            var atCreation = Replay.StateAt(db, b.Project, created);
            var atRename = Replay.StateAt(db, b.Project, renamed);
            Check(end.StoppedAt == stop && end.Seq == stop - 1 || end.StoppedAt == stop && end.Seq == renamed || end.StoppedAt == stop && end.Seq < stop,
                  $"an unrecognised {kind} event that says it is irreversible stops replay at its sequence ({stop})");
            Check(end.Tasks.All(t => t.Id != "late") && end.Tasks.Single(t => t.Id == alpha).Title == "Alpha renamed" && atCreation.Tasks.Single(t => t.Id == alpha).Title == "Alpha" && atRename.Tasks.Single(t => t.Id == alpha).Title == "Alpha renamed"
                  && end.Tasks.Single(t => t.Id == "legacy").Title == "Legacy task" && end.Notes.Any(n => n.Contains("not recorded")) && !atCreation.Tasks.Any(t => t.Title == "Alpha renamed"),
                  $"after the {kind} stop, a task created later is absent, a later rename is not shown, a task shows the title it had at the chosen event, and a history without title evidence says so");
        }
        string vm = Path.Combine(folder, "task_purge", "agenthub.db");
        var hub = Hub(new WorkerClient(new FakeWorker("replay-vm", new MemoryVault())), folder);
        await hub.OpenAsync(vm, "Atlas");
        await Until(() => hub.CanWrite && hub.Tasks.Count >= 2);
        await hub.EnterReplayCommand.RunAsync();
        await Until(() => hub.Replaying && hub.ReplayHeading.Length > 0);
        Check(hub.ReplayHeading.Contains("Replay stops after event") && !hub.ReplayLines.Any(l => l.Contains("Created after the stop")), "the window heading names the last event actually shown, and nothing past the stop is presented");
        await hub.LeaveReplayCommand.RunAsync();
        await hub.ReleaseWriteLockAsync();
    }

    // 5 · citations are checked against the passages offered -----------------------------------------------------------------------------------------------
    private static async Task Citations(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        await CheckpointI.LocalTeam(b, answer: r => r.Model == "reviewer-b:2" ? CheckpointI.Text(r,
            r.Packet.Contains("QONE") ? "Thirty days [1]." : r.Packet.Contains("QTWO") ? "See passage [9]." : r.Packet.Contains("QTHREE") ? "Thirty days [1] and also [9]." : "Huge reference [99999999999999999999].") : CheckpointI.Text(r, "ok"));
        string doc = (await b.W.AddDocumentAsync(b.Db, C(), b.Project, "policy.md", "Refunds are accepted within 30 days of purchase.")).Id;
        foreach (var q in new[] { "QONE refund window", "QTWO refund window", "QTHREE refund window", "QFOUR refund window" }) await b.W.AskDocumentsAsync(b.Db, C(), b.Project, q, "reviewer");
        var a = await b.W.ReadAnswersAsync(b.Db, b.Project);
        var cite = a[0].Citations.Single(c => c.Cited);
        var passage = await b.W.OpenPassageAsync(b.Db, cite.DocId, cite.Revision, cite.Start, cite.Length);
        Check(a[0].Status == "answered" && a[0].InvalidRefs == null && cite.N == 1 && passage.Text.Contains("30 days"), "a valid reference is cited and reopens its passage");
        Check(a[1].Status == "invalid_citations" && a[1].InvalidRefs!.SequenceEqual(["[9]"]) && !a[1].Citations.Any(c => c.Cited), "a reference to a passage that was not offered is reported, never counted, and the answer is not called answered");
        Check(a[2].Status == "partial" && a[2].InvalidRefs!.SequenceEqual(["[9]"]) && a[2].Citations.Count(c => c.Cited) == 1, "a mixed answer keeps its valid citation and exposes the invalid one");
        Check(a[3].Status == "invalid_citations" && a[3].InvalidRefs!.Single().StartsWith("[9999") && One<long>(b.Db, "SELECT count(*) FROM doc_citations WHERE cited=1") == 2, "an oversized numeric reference is invalid, not a crash, and cites nothing");
        var row = new AnswerRow(a[1]);
        Check(row.Basis.Contains("[9]") && row.Basis.Contains("not offered"), "the window explains the invalid evidence beside the answer");
    }

    // 6 · export and restore use one verified inventory ------------------------------------------------------------------------------------------------
    private static async Task Snapshot(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        string task = b.Task("Snap", "x");
        string blobs = Path.Combine(Path.GetDirectoryName(b.Db)!, "blobs");
        Directory.CreateDirectory(blobs);
        File.WriteAllText(Path.Combine(blobs, "referenced"), "REFERENCED-FIXTURE");
        File.WriteAllText(Path.Combine(blobs, "stray.txt"), "STRAY-FIXTURE");
        Sql(b.Db, $"INSERT INTO outputs(id,task_id,revision,text,author_role,created_at,content_hash,kind,blob_path,byte_size) VALUES('blobby','{task}',1,'(image)','builder','2000-01-01','h','image','blobs/referenced',18)");
        string package = Path.Combine(folder, "package");
        int liveBefore = (int)One<long>(b.Db, "SELECT count(*) FROM tasks");
        Portability.AfterSnapshot = () => b.W.CreateTaskAsync(b.Db, "during-export", b.Project, "Written during the export", "late").GetAwaiter().GetResult();
        var manifest = await b.W.ExportWorkspaceAsync(b.Db, package);
        Portability.AfterSnapshot = null;
        int logged = File.ReadAllLines(Path.Combine(package, "events.jsonl")).Length;
        Check(One<long>(Path.Combine(package, "agenthub.db"), "SELECT count(*) FROM events") == logged && manifest.Tasks == liveBefore && One<long>(b.Db, "SELECT count(*) FROM tasks") == liveBefore + 1
              && !File.ReadAllText(Path.Combine(package, "events.jsonl")).Contains("Written during the export"), "an export concurrent with an ordinary write keeps its event log, counts and database on the same snapshot");
        Check(manifest.Files.Select(f => f.Path).Order().SequenceEqual(["agenthub.db", "blobs/referenced", "events.jsonl"]), "the export inventory is exactly the database, the event log and the output files the snapshot names; an unreferenced file in the blobs folder is left out");

        // Restore only what the manifest lists, all of it verified.
        var w2 = new WorkerClient(new FakeWorker("snap-restore", new MemoryVault()));
        string stray = Path.Combine(folder, "stray-package");
        CopyDir(package, stray);
        File.WriteAllText(Path.Combine(stray, "blobs", "benign.txt"), "benign fixture");
        string t1 = Path.Combine(folder, "t1");
        var unlisted = await WorkerOutcome(() => w2.RestoreWorkspaceAsync(stray, t1));
        File.Delete(Path.Combine(stray, "blobs", "benign.txt"));
        File.Delete(Path.Combine(stray, "events.jsonl"));
        var missing = await WorkerOutcome(() => w2.RestoreWorkspaceAsync(stray, t1));
        Check(unlisted == "unlisted_file" && missing == "missing_artifact" && !Directory.Exists(t1), "a package with an unlisted file, or without a listed one, is refused and the destination is untouched");

        string t2 = Path.Combine(folder, "t2");
        Portability.AfterStagedCopy = n => { if (n == 2) throw new IOException("disk removed"); };
        var cut = await WorkerOutcome(() => w2.RestoreWorkspaceAsync(package, t2));
        Portability.AfterStagedCopy = null;
        bool clean = !Directory.Exists(t2) || !Directory.EnumerateFileSystemEntries(t2).Any();
        Portability.BeforeActivation = () => throw new IOException("power cut");
        var cutLate = await WorkerOutcome(() => w2.RestoreWorkspaceAsync(package, t2));
        Portability.BeforeActivation = null;
        var ok = await w2.RestoreWorkspaceAsync(package, t2);
        Check(cut != "ok" && cutLate != "ok" && clean && File.Exists(ok.DatabasePath) && File.Exists(Path.Combine(t2, "blobs", "referenced")) && !File.Exists(Path.Combine(t2, "blobs", "stray.txt")) && Directory.GetDirectories(folder, ".restoring-*").Length == 0,
              "an interrupted copy and an interrupted activation each leave the destination reusable and no staging folder behind; the next restore succeeds with exactly the listed files");
        string t3 = Path.Combine(folder, "t3");
        var tampered = Path.Combine(folder, "tampered");
        CopyDir(package, tampered);
        File.WriteAllText(Path.Combine(tampered, "blobs", "referenced"), "CHANGED");
        Check(await WorkerOutcome(() => w2.RestoreWorkspaceAsync(tampered, t3)) == "hash_mismatch" && !Directory.Exists(t3), "an altered output file is refused on its hash");
        File.Delete(Path.Combine(blobs, "referenced"));
        Check(await WorkerOutcome(() => b.W.ExportWorkspaceAsync(b.Db, Path.Combine(folder, "package2"))) == "missing_output_file", "an export refuses, with the reason, when a file an output names is missing");
    }

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var d in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(d.Replace(from, to));
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)) File.Copy(f, f.Replace(from, to));
    }

    // 7 · sleep and wake reach the window through a lifecycle adapter ----------------------------------------------------------------------------------------
    private static async Task Signals(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        await CheckpointI.LocalTeam(b, answer: r => CheckpointI.Text(r, "A slow answer that streams while the signal arrives and the computer wakes again.", 250));
        await b.W.SetProjectSettingsAsync(b.Db, C(), b.Settings with { AutoReview = false });
        string t1 = b.Task("Streamer", "Write"), t2 = b.Task("Mover", "Move me");
        var hub = Hub(b.W, folder);
        await hub.OpenAsync(b.Db, "Atlas");
        await Until(() => hub.CanWrite && hub.Tasks.Count == 2);
        var signals = new ScriptedSignals();
        var adapter = new LifecycleAdapter(hub, signals);
        var run = await b.W.DispatchAsync(b.Db, C(), t1, "builder");
        await Until(() => b.Attempt(run.Id).Status == "streaming");
        int requests = b.Local.Requests;
        signals.Raise(PowerSignal.Suspend);
        await adapter.Last;
        Sql(b.Db, $"UPDATE attempts SET lease_expires='2000-01-01T00:00:00.0000000Z' WHERE id='{run.Id}'");
        signals.Raise(PowerSignal.Resume);
        await adapter.Last;
        var done = await b.Settled(run.Id);
        Check(signals.Subscribers == 1 && adapter.Delivered == 2 && done.Status == "completed" && done.PartialText.Contains("wakes again") && b.Local.Requests == requests,
              "a simulated suspend and resume delivered through the lifecycle adapter keep a streaming attempt alive, refresh its lease and resend nothing");

        hub.SelectedTask = hub.Tasks.First(t => t.Title == "Mover");
        b.Fake.AfterHandle = r => r.Op == "moveTask" ? throw new WorkerException(new("outcome_unknown", "The worker stopped while handling the move.", "Check, then repeat.")) : Task.CompletedTask;
        await hub.MoveTaskCommand.RunAsync("in_progress");
        b.Fake.AfterHandle = null;
        signals.Raise(PowerSignal.Resume);
        await adapter.Last;
        await Until(() => hub.Tasks.First(t => t.Title == "Mover").Status == "in progress");
        Check(hub.Notice == null, "the same entry point settles a write whose answer was lost across the sleep, without sending it again");

        adapter.Dispose();
        int delivered = adapter.Delivered;
        signals.Raise(PowerSignal.Resume);
        Check(signals.Subscribers == 0 && adapter.Delivered == delivered, "on shutdown the adapter unsubscribes and later signals are ignored");
        using var real = new WindowsPowerSignals();
        Check(!OperatingSystem.IsWindows() || real.Available, "the Windows suspend/resume notification registers on this machine (" + real.Status + "); a physical suspend was not performed");
        await hub.ReleaseWriteLockAsync();
    }
}
