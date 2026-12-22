namespace RoleCrew.EventStore;

public sealed partial class SqliteEventStore
{
    // Fence the writer before acknowledging the command. Even an adapter that
    // ignores cancellation can no longer append to the interrupted attempt.
    public void InterruptRun(string runId, string ownerId, bool stop) => Transaction(true, db =>
    {
        InterruptRun(db, runId, ownerId, stop);
        return 0;
    });

    private void InterruptRun(DbSession db, string runId, string ownerId, bool stop, string? end = null)
    {
        var actor = Owner(ownerId);
        var state = State(db, runId);
        var target = stop ? "cancelled" : "paused";
        if (state == target) return;
        if (!stop && state == "awaiting_approval" && PendingEntries(db, runId).Any(e =>
                e.Request is { } request && request.TryGetProperty("replyIssue", out var issue) && issue.GetString() != null))
            throw new InvalidOperationException("Answer the pending request or stop the run.");
        if (state is "completed" or "failed" or "cancelled" ||
            (!stop && state is not ("awaiting_approval" or "running")))
            throw new InvalidOperationException("This run cannot be interrupted in its current state.");

        var attempts = db.Query("""
            SELECT turn_id, lease_id, may_write FROM turns
            WHERE run_id=$p0 AND status='active' ORDER BY turn_id
            """, row => (Turn: row.GetString(0), Lease: row.GetString(1), MayWrite: row.GetBoolean(2)), runId);
        foreach (var attempt in attempts)
        {
            Interrupt(db, runId, attempt.Turn, attempt.Lease, attempt.MayWrite, "cancel");
            if (!stop && attempt.MayWrite) target = "needs_reconciliation";
        }
        ChangeState(db, runId, target, !stop ? "Owner paused the run" : end == "stalled" ? "The crew stopped making progress, and you stopped the run." : "You stopped the run.",
            actor, end: stop ? end : null);
    }

    public void ResumeForApproval(string runId, string ownerId) => Transaction(true, db =>
    {
        if (State(db, runId) != "paused") throw new InvalidOperationException("Only a paused run can resume.");
        ChangeState(db, runId, "awaiting_approval", "Owner requested a fresh dispatch preview", Owner(ownerId));
        return 0;
    });
}

