using Microsoft.Data.Sqlite;
using RoleCrew.EventStore;
using System.Text;

internal static partial class Program
{
    private static void EdgeCases()
    {
        using var temp = new TemporaryFolder();
        var original = Open(temp.Path);
        original.Append(Run, 0, Creation());
        var ttl = TimeSpan.FromSeconds(1);
        var read = original.Acquire(Run, "read", "analyst", "preview", ttl, AttemptEffect.ReadOnly);
        var db = Open(temp.Path, 1);
        Check(db.Snapshot(Run).State == "paused", "interrupted read waits for the owner before dispatch");
        Refuses(() => db.Acquire(Run, "read", "analyst", "preview", ttl, AttemptEffect.ReadOnly));
        db.Resume(Run, "owner");
        var winners = new System.Collections.Concurrent.ConcurrentBag<AttemptLease>();
        Parallel.For(0, 6, _ =>
        {
            try { winners.Add(db.Acquire(Run, "read", "analyst", "preview", ttl, AttemptEffect.ReadOnly)); }
            catch (InvalidOperationException) { }
        });
        var winner = winners.Single();
        var ledger = Event("agent-ledger", "rolecrew.ledger.updated", new { section = "facts", op = "append", value = "late" }, Agent);
        Refuses(() => db.Append(Run, db.Snapshot(Run).LastSeq, ledger));
        Refuses(() => db.AppendTurn(winner, db.Snapshot(Run).LastSeq, ledger with { Actor = new EventActor("agent", "other") }));
        Check(db.Snapshot(Run).Ledger.Count == 0, "worker output requires a live lease for its recorded agent");
        Refuses(() => db.Complete(read));
        Refuses(() => db.AppendTurn(read, db.Snapshot(Run).LastSeq, Event("late", "message.started",
            new { messageId = "late", turnId = "read" }, Agent)));
        db.Complete(winner);
        db.Complete(winner);
        Check(db.Snapshot(Run).Turns.Single().Status == "completed", "one competing dispatcher wins and old lease tokens remain fenced");
        var first = db.Acquire(Run, "first", "analyst", "preview", ttl, AttemptEffect.MayWrite);
        var second = db.Acquire(Run, "second", "analyst", "preview", ttl, AttemptEffect.MayWrite);
        var later = db.Acquire(Run, "live", "analyst", "preview", TimeSpan.FromMinutes(1), AttemptEffect.MayWrite);
        db = Open(temp.Path, 2);
        db.Reconcile(first, Reconciliation.Retry, "owner");
        Check(db.Snapshot(Run).State == "needs_reconciliation", "resolving one of two unknown writes keeps dispatch blocked");
        db.Reconcile(second, Reconciliation.AlreadyApplied, "owner");
        Refuses(() => db.Acquire(Run, "first", "analyst", "preview", ttl, AttemptEffect.ReadOnly));
        var retry = db.Acquire(Run, "first", "analyst", "preview", ttl, AttemptEffect.MayWrite);
        Refuses(() => db.Complete(first));
        db = Open(temp.Path, 3);
        db.Reconcile(retry, Reconciliation.Stop, "owner");
        Refuses(() => db.Complete(later));
        db.Reconcile(later, Reconciliation.AlreadyApplied, "owner");
        db.Rebuild();
        Check(db.Snapshot(Run).State == "cancelled", "stop fences surviving leases and later decisions cannot restart a cancelled run");

        using var redaction = new TemporaryFolder();
        var path = Path.Combine(redaction.Path, "redaction.db");
        const string known = "disposable-value-006";
        var shaped = "sk-proj-" + new string('X', 30);
        var scrubbed = new SqliteEventStore(path, knownSecrets: [known]);
        scrubbed.Append(Run, 0, Creation());
        scrubbed.Append(Run, 2, Event("secret-message", "message.user_posted", new { to = "all", text = known + " / " + shaped }));
        Check(scrubbed.Snapshot(Run).Thread.Single().Text == "[REDACTED] / [REDACTED]", "known and key-shaped secrets are removed before projection");
        Refuses(() => scrubbed.Acquire(Run, known, "analyst", "preview", ttl, AttemptEffect.ReadOnly));
        var stream = scrubbed.Acquire(Run, "stream", "analyst", "preview", ttl, AttemptEffect.ReadOnly);
        scrubbed.AppendTurn(stream, scrubbed.Snapshot(Run).LastSeq,
            Event("start", "message.started", new { turnId = "stream", messageId = "partial" }, Agent),
            Event("part", "message.delta", new { turnId = "stream", messageId = "partial", text = known[..8] }, Agent));
        Refuses(() => scrubbed.AppendTurn(stream, scrubbed.Snapshot(Run).LastSeq,
            Event("remainder", "message.delta", new { turnId = "stream", messageId = "partial", text = known[8..] }, Agent)));
        Check(scrubbed.Snapshot(Run).Thread.Last().Text == known[..8], "streamed chunks cannot reconstruct a credential in the thread");
        foreach (var file in Directory.EnumerateFiles(redaction.Path))
        {
            var bytes = Encoding.UTF8.GetString(File.ReadAllBytes(file));
            Check(!bytes.Contains(known) && !bytes.Contains(shaped), "no planted credential in " + Path.GetFileName(file));
        }
        using var sql = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource = path}.ToString());
        sql.Open();
        using var migrate = sql.CreateCommand();
        migrate.CommandText = "PRAGMA user_version=4";
        migrate.ExecuteNonQuery();
        Refuses(() => new SqliteEventStore(path));
        Check(true, "newer database migrations are refused");
    }
}
