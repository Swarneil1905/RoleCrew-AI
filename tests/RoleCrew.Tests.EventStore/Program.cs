using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RoleCrew.EventStore;

internal static partial class Program
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch.AddYears(56);
    private const string Run = "sales";
    private static readonly EventActor Owner = new("user", "owner");
    private static readonly EventActor Agent = new("agent", "analyst");

    private static EventData Event(string id, string type, object payload, EventActor? actor = null) =>
        new(id, type, actor ?? Owner, Start, JsonSerializer.SerializeToElement(payload));
    private static EventData[] Creation() => [
        Event("created", "run.created", new { crewId = "crew", crewSnapshotHash = "abc", goal = "Review sales", workspace = "test" }),
        Event("running", "run.state_changed", new { from = "planned", to = "running", reason = "start" })];
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    private static void Refuses(Action work)
    {
        try { work(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("Expected the store to reject this operation");
    }
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
    private static SqliteEventStore Open(string folder, int seconds = 0) =>
        new(Path.Combine(folder, "rolecrew.db"), new FixedClock(Start.AddSeconds(seconds)));

    private static async Task Main(string[] args)
    {
        if (args is ["fixture-lease", var targetProfile])
        {
            var db = new SqliteEventStore(Path.Combine(targetProfile, "events.db"));
            if (db.Snapshot(Run).State == "paused") db.Resume(Run, "fixture-owner");
            db.Acquire(Run, "interrupted", "engineer", "fixture", TimeSpan.FromHours(1), AttemptEffect.MayWrite);
            Console.WriteLine(db.LastSequence(Run));
            return;
        }
        if (args is ["verify-fence", var recoveredProfile])
        {
            var db = new SqliteEventStore(Path.Combine(recoveredProfile, "events.db"));
            if (db.Snapshot(Run).State != "needs_reconciliation" || db.Snapshot(Run).Turns.Single().Status != "uncertain")
                throw new InvalidOperationException("Replacement did not fence the unexpired write.");
            Console.WriteLine(db.LastSequence(Run));
            return;
        }
        if (args is ["seed-desktop", var profile])
        {
            var db = new SqliteEventStore(Path.Combine(profile, "events.db"));
            db.Append(Run, 0, Creation());
            db.Append(Run, 2, Event("saved", "message.user_posted", new { to = "all", text = "Saved before restart" }));
            return;
        }
        if (args is ["worker", var dir]) { await Worker(dir); return; }
        if (args is ["recover", var folder]) { Restart(folder); return; }
        using var temp = new TemporaryFolder();
        SummaryChecks();
        ReopenBlockedProfile();
        Journal(temp.Path);
        RunInterruptions();
        StateMachineChecks();
        EdgeCases();
        OwnerInput();
        ProfileVault();
        using (var shutdown = new TemporaryFolder())
        {
            var db = Open(shutdown.Path);
            db.Append(Run, 0, Creation());
            db.Append("readonly", 0, Creation().Select(item => item with { EventId = "other-" + item.EventId }).ToArray());
            var read = db.Acquire("readonly", "read", "analyst", "preview", TimeSpan.FromMinutes(5), AttemptEffect.ReadOnly);
            var write = db.Acquire(Run, "write", "engineer", "preview", TimeSpan.FromMinutes(5), AttemptEffect.MayWrite);
            db.PauseForShutdown();
            db.PauseForShutdown();
            var reopened = Open(shutdown.Path);
            Check(reopened.Snapshot("readonly").State == "paused" && reopened.Snapshot(Run).State == "needs_reconciliation",
                "planned shutdown pauses reads and fences possible writes across restart");
            Refuses(() => reopened.Complete(read));
            Refuses(() => reopened.Complete(write));
        }
        using (var mixed = new TemporaryFolder())
        {
            var db = Open(mixed.Path);
            db.Append(Run, 0, Creation());
            var lead = db.Acquire(Run, "lead", "writer", "p1", TimeSpan.FromMinutes(10), AttemptEffect.MayWrite);
            var worker = db.Acquire(Run, "worker", "reviewer", "p2", TimeSpan.FromMinutes(5), AttemptEffect.ReadOnly);
            db.RequestRuntimeApproval(worker, JsonSerializer.SerializeToElement(new { turnId = worker.TurnId, approvalId = "half",
                kind = "budget", detail = "Half used", rule = "Check budget", replyIssue = "reviewer sent no reply." }));
            var reopened = Open(mixed.Path, 301);
            reopened.RecoverAfterTakingOwnership();
            reopened.Rebuild();
            Check(reopened.Snapshot(Run).State == "needs_reconciliation" &&
                reopened.Snapshot(Run).Turns.Single(t => t.TurnId == lead.TurnId).Status == "uncertain",
                "a worker reply timeout must fence its lead's possible write before ending a run");
            reopened.Reconcile(lead, Reconciliation.Stop, "owner");
            Check(reopened.Snapshot(Run).State == "cancelled", "the owner can settle the interrupted writer");
        }
        using var crash = new TemporaryFolder();
        using (var child = Child("worker", crash.Path))
        {
            try
            {
                string? line;
                do { line = await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30)); }
                while (line is not null && line != "KILL POINT");
                Check(line == "KILL POINT", "child reached a committed dispatch and an unacknowledged external write");
            }
            finally
            {
                if (!child.HasExited) child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
        using var restart = Child("recover", crash.Path);
        var output = restart.StandardOutput.ReadToEndAsync();
        await restart.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Console.Write(await output);
        Check(restart.ExitCode == 0, "fresh process recovered the WAL after abrupt termination");
    }

    private static Process Child(string mode, string folder)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true };
        start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add(mode);
        start.ArgumentList.Add(folder);
        return Process.Start(start)!;
    }

    private static void Journal(string folder)
    {
        var db = Open(folder);
        var create = Creation();
        db.Append(Run, 0, create);
        db.Append(Run, 0, create);
        Check(db.Read(Run).Count == 2, "an exact retry after commit produces no duplicate events");
        Refuses(() => db.Append(Run, 0, Event("other", "run.created", create[0].Payload)));
        var lease = db.Acquire(Run, "work", "analyst", "preview", TimeSpan.FromMinutes(1), AttemptEffect.ReadOnly);
        var entries = new[] {
            Event("m1", "message.started", new { messageId = "reply", turnId = "work" }, Agent),
            Event("m2", "message.delta", new { messageId = "reply", turnId = "work", text = "€42\n第二行" }, Agent),
            Event("m3", "message.completed", new { messageId = "reply", turnId = "work" }, Agent),
            Event("l1", "rolecrew.ledger.updated", new { section = "facts", op = "append", value = "Refund" }, Agent),
            Event("c1", "rolecrew.usage.recorded", new { turnId = "work", tokensIn = 3, tokensOut = 2, usd = "0.000000001", priceStatus = "known" }, Agent),
            Event("c2", "rolecrew.usage.recorded", new { turnId = "work", tokensIn = 1, tokensOut = 0, usd = (string?)null, priceStatus = "unknown" }, Agent),
            Event("a1", "rolecrew.approval.requested", new { approvalId = "gate", turnId = "work", kind = "write", detail = "Save", rule = (string?)null }, Agent)
        };
        db.AppendTurn(lease, db.Read(Run).Count, entries);
        db.Append(Run, db.Read(Run).Count, Event("a2", "rolecrew.approval.decided", new { approvalId = "gate", decision = "approve", note = "yes" }));
        var decision = db.DecidedInbox(null, 0).Single();
        Check(decision.Request.GetProperty("detail").GetString() == "Save" && decision.Decision == "approve" && decision.Note == "yes",
            "decision history joins the original request and the recorded decision");
        Check(db.DecidedInbox(Run, 1).Count == 0 && db.DecidedInbox("another", 0).Count == 0, "decision history respects offset and run");
        var before = db.Snapshot(Run);
        Check(before.Thread.Single().Text == "€42\n第二行" && before.Thread.Single().Complete, "thread deltas retain Unicode in order");
        Check(before.Ledger.Single().Value == "Refund" && before.Approvals.Single().Status == "approve", "ledger and owner decision project from events");
        Check(before.Costs[0].Usd == "0.000000001" && before.Costs[1].Usd is null, "known fractional costs and unknown prices remain distinct");
        db.Rebuild();
        Check(JsonSerializer.Serialize(before) == JsonSerializer.Serialize(db.Snapshot(Run)), "rebuilding every projection reproduces the live snapshot");
        var head = before.LastSeq;
        Refuses(() => db.Append(Run, head, Event("atomic1", "rolecrew.ledger.updated", new { section = "facts", op = "append", value = "rollback" }),
            Event("atomic2", "rolecrew.approval.decided", new { approvalId = "missing", decision = "reject" })));
        Check(db.Read(Run).Count == head && db.Snapshot(Run).Ledger.Count == 1, "a failed projection rolls back the entire batch");
        using var sql = new SqliteConnection("Data Source=" + Path.Combine(folder, "rolecrew.db"));
        sql.Open();
        using var cmd = sql.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode";
        Check((string?)cmd.ExecuteScalar() == "wal", "database runs in WAL mode");
        foreach (var action in new[] { "DELETE FROM events", "UPDATE events SET version=2" })
        {
            cmd.CommandText = action;
            try { cmd.ExecuteNonQuery(); throw new Exception("journal was mutable"); }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19) { }
        }
    }

    private static async Task Worker(string dir)
    {
        var db = Open(dir);
        // Keep a reader on the original snapshot so committed frames remain in the WAL at death.
        using var reader = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = Path.Combine(dir, "rolecrew.db"), Pooling = false }.ToString());
        reader.Open();
        using var snapshot = reader.BeginTransaction(deferred: true);
        using var pin = reader.CreateCommand();
        pin.Transaction = snapshot;
        pin.CommandText = "SELECT count(*) FROM events";
        pin.ExecuteScalar();
        db.Append(Run, 0, Creation());
        var done = db.Acquire(Run, "accepted", "analyst", "preview", TimeSpan.FromSeconds(5), AttemptEffect.MayWrite);
        File.AppendAllText(Path.Combine(dir, "effects.txt"), "accepted\n");
        db.Complete(done);
        db.Acquire(Run, "read", "analyst", "preview", TimeSpan.FromSeconds(5), AttemptEffect.ReadOnly);
        var uncertain = db.Acquire(Run, "ambiguous", "analyst", "preview", TimeSpan.FromSeconds(5), AttemptEffect.MayWrite);
        File.AppendAllText(Path.Combine(dir, "effects.txt"), "ambiguous\n");
        File.WriteAllText(Path.Combine(dir, "lease.json"), JsonSerializer.Serialize(uncertain));
        Console.WriteLine("KILL POINT");
        Console.Out.Flush();
        await Task.Delay(Timeout.Infinite);
    }

    private static void Restart(string dir)
    {
        Check(new FileInfo(Path.Combine(dir, "rolecrew.db-wal")).Length > 32, "restart reads uncheckpointed WAL frames");
        var live = Open(dir, 4);
        Check(live.Snapshot(Run).State == "running", "an unexpired lease survives startup");
        var db = Open(dir, 5);
        var old = JsonSerializer.Deserialize<AttemptLease>(File.ReadAllText(Path.Combine(dir, "lease.json")))!;
        Check(db.Snapshot(Run).State == "needs_reconciliation", "expiry at the exact deadline fences a possibly executed write");
        var atRecovery = db.Read(Run).Count;
        db.RecoverExpired();
        db.Rebuild();
        Check(Open(dir, 5).Read(Run).Count == atRecovery, "repeated recovery and replay do not re-interrupt turns");
        Refuses(() => db.Resume(Run, "owner"));
        Refuses(() => db.Complete(old));
        Refuses(() => db.Acquire(Run, "ambiguous", "analyst", "preview", TimeSpan.FromSeconds(5), AttemptEffect.MayWrite));
        db.Reconcile(old, Reconciliation.AlreadyApplied, "owner");
        Refuses(() => db.Acquire(Run, "accepted", "analyst", "preview", TimeSpan.FromSeconds(5), AttemptEffect.MayWrite));
        Refuses(() => db.Acquire(Run, "ambiguous", "analyst", "preview", TimeSpan.FromSeconds(5), AttemptEffect.MayWrite));
        var read = db.Acquire(Run, "read", "analyst", "preview", TimeSpan.FromSeconds(5), AttemptEffect.ReadOnly);
        db.Complete(read);
        Check(db.Snapshot(Run).Turns.All(t => t.Status == "completed"), "accepted work stays complete and the interrupted read resumes");
        Check(File.ReadAllLines(Path.Combine(dir, "effects.txt")).SequenceEqual(new[] { "accepted", "ambiguous" }), "neither acknowledged nor reconciled writes were dispatched twice");
    }
    private sealed class TemporaryFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("rolecrew-store-").FullName;
        public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(Path, true); }
    }
}

