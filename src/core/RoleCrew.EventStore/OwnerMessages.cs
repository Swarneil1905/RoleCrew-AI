using System.Text.Json;

namespace RoleCrew.EventStore;

public sealed record OwnerNote(string MessageId, string Text);

public sealed partial class SqliteEventStore
{
    public const int MaxOwnerMessageChars = 8000;

    // `to` is null for everyone, or the agent ids addressed.
    public string PostOwnerMessage(string runId, string ownerId, IReadOnlyList<string>? to, string text) => Transaction(true, db =>
    {
        text = text.Trim();
        if (text.Length == 0 || text.Length > MaxOwnerMessageChars)
            throw new ArgumentException($"A message needs 1 to {MaxOwnerMessageChars} characters.");
        if (State(db, runId) is "completed" or "failed" or "cancelled")
            throw new InvalidOperationException("This run has ended.");
        return Record(db, runId, "message.user_posted", new { to = to is { Count: > 0 } ? (object)to : "all", text }, Owner(ownerId));
    });

    // Posted after the agent's latest turn start and not yet in a packet. The first post is the goal, already sent.
    public IReadOnlyList<OwnerNote> UndeliveredNotes(string runId, string agentId) => Transaction(false, db => db.Query("""
        SELECT message, text FROM thread
        WHERE run_id=$p0 AND turn IS NULL AND complete=1 AND recipients IS NOT NULL
          AND seq > (SELECT min(seq) FROM thread WHERE run_id=$p0 AND turn IS NULL AND complete=1 AND recipients IS NOT NULL)
          AND seq > COALESCE((SELECT max(seq) FROM events WHERE run_id=$p0 AND type='turn.started'
                AND event_id IN (SELECT lease_id FROM turns WHERE run_id=$p0 AND agent=$p1)), 0)
          AND (recipients='"all"' OR recipients LIKE '%"' || $p1 || '"%')
        ORDER BY seq
        """, r => new OwnerNote(r.GetString(0), r.GetString(1)), runId, agentId));

    public bool ReconcileInterrupted(string runId, string ownerId, Reconciliation decision)
    {
        var leases = Transaction(false, db => db.Query("SELECT turn_id, lease_id FROM turns WHERE run_id=$p0 AND status='uncertain'",
            r => new AttemptLease(runId, r.GetString(0), r.GetString(1)), runId));
        foreach (var lease in leases) Reconcile(lease, decision, ownerId);
        return leases.Count != 0;
    }
}
