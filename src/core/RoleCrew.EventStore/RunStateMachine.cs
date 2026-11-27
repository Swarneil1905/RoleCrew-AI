namespace RoleCrew.EventStore;

public static class RunStateMachine
{
    public static bool Allows(string from, string to) => (from, to) switch
    {
        ("planned", "running" or "awaiting_approval" or "cancelled" or "failed") => true,
        ("running", "awaiting_approval" or "paused" or "needs_reconciliation" or "completed" or "failed" or "cancelled") => true,
        ("awaiting_approval", "running" or "paused" or "needs_reconciliation" or "failed" or "cancelled") => true,
        ("paused", "awaiting_approval" or "running" or "needs_reconciliation" or "cancelled" or "failed") => true,
        ("needs_reconciliation", "running" or "cancelled") => true,
        _ => false
    };

    internal static void Require(string from, string to)
    {
        if (!Allows(from, to)) throw new InvalidOperationException($"Illegal run transition: {from} -> {to}.");
    }
}

public sealed partial class SqliteEventStore
{
    public void Transition(string run, string expectedFrom, string to, string reason) => Transaction(true, db =>
    {
        RunStateMachine.Require(expectedFrom, to);
        if (State(db, run) != expectedFrom) throw new InvalidOperationException("Stale run state.");
        if (expectedFrom == "needs_reconciliation" || to == "needs_reconciliation" ||
            (to is "completed" or "failed" or "cancelled" &&
             (long)db.Scalar("SELECT count(*) FROM turns WHERE run_id=$p0 AND status IN ('active','uncertain')", run)! != 0))
            throw new InvalidOperationException("Use recovery to resolve outstanding attempts.");
        ChangeState(db, run, to, reason, SystemActor);
        return 0;
    });

    public IReadOnlyList<string> ListRuns() => Transaction(false, db =>
        db.Query("SELECT run_id FROM runs ORDER BY rowid DESC", r => r.GetString(0)));
}
