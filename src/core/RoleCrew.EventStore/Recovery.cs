using System.Text.Json;

namespace RoleCrew.EventStore;

public sealed partial class SqliteEventStore
{
    private static readonly EventActor SystemActor = new("system", null);

    private string Record(DbSession db, string run, string type, object payload, EventActor actor, string? cause = null)
    {
        var id = nextEventId();
        var seq = Head(db, run) + 1;
        var item = new EventData(id, type, actor, clock.GetUtcNow(), JsonSerializer.SerializeToElement(payload),
            CausationId: cause);
        Insert(db, run, seq, contract.Prepare(run, seq, item));
        return id;
    }

    private void ChangeState(DbSession db, string run, string to, string reason, EventActor actor, string? cause = null, string? end = null)
    {
        var from = State(db, run);
        if (from != to) RunStateMachine.Require(from, to);
        if (from != to && to is "completed" or "failed" or "cancelled")
            Record(db, run, "rolecrew.run.ended", new { reason = end ?? (to == "failed" ? "failed" : to == "cancelled" ? "owner_stopped" : "crew_finished"), detail = reason }, actor, cause);
        if (from != to) Record(db, run, "run.state_changed", new { from, to, reason }, actor, cause);
    }

    public AttemptLease Acquire(string run, string turnId, string agentId, string previewId, TimeSpan ttl, AttemptEffect effect)
    {
        if (ttl <= TimeSpan.Zero || !Enum.IsDefined(effect)) throw new ArgumentOutOfRangeException();
        return Transaction(true, db =>
        {
            if (State(db, run) != "running") throw new InvalidOperationException("Resume or reconcile the run before dispatch.");
            if ((long)db.Scalar("SELECT count(*) FROM turns WHERE run_id=$p0 AND status='active' AND expires<=$p1",
                run, Stamp(clock.GetUtcNow()))! != 0)
                throw new InvalidOperationException("Recover expired attempts before dispatch.");
            var expires = Stamp(clock.GetUtcNow().Add(ttl));
            // A retried write still needs an intent record even if its caller asks for a read lease.
            var previous = db.Query("SELECT agent,preview,may_write FROM turns WHERE run_id=$p0 AND turn_id=$p1",
                r => (Agent: r.GetString(0), Preview: r.GetString(1), MayWrite: r.GetBoolean(2)), run, turnId);
            if (previous.Count != 0 && (previous[0].Agent != agentId || previous[0].Preview != previewId ||
                previous[0].MayWrite && effect == AttemptEffect.ReadOnly))
                throw new InvalidOperationException("A retry must match its original dispatch.");
            var leaseId = Record(db, run, "turn.started", new { turnId, agentId, leaseExpiresAt = expires, previewId }, SystemActor);
            if (effect == AttemptEffect.MayWrite)
                Record(db, run, "rolecrew.turn.write_intent", new { turnId, leaseId }, SystemActor, leaseId);
            return new AttemptLease(run, turnId, leaseId);
        });
    }

    private string RequireActive(DbSession db, AttemptLease lease)
    {
        var active = db.Scalar("""
            SELECT agent FROM turns WHERE run_id=$p0 AND turn_id=$p1 AND lease_id=$p2 AND status='active' AND expires>$p3
            """, lease.RunId, lease.TurnId, lease.LeaseId, Stamp(clock.GetUtcNow()));
        return (string?)active ?? throw new InvalidOperationException("The attempt lease is no longer active.");
    }

    public void Complete(AttemptLease lease) => Transaction(true, db =>
    {
        if ((string?)db.Scalar("SELECT status FROM turns WHERE run_id=$p0 AND turn_id=$p1 AND lease_id=$p2",
            lease.RunId,lease.TurnId,lease.LeaseId) == "completed") return 0;
        RequireActive(db, lease);
        CompleteTurn(db, lease);
        return 0;
    });

    private void CompleteTurn(DbSession db, AttemptLease lease) =>
        Record(db, lease.RunId, "turn.completed", new { turnId = lease.TurnId, stopReason = "completed" }, SystemActor, lease.LeaseId);

    // A known read-only failure can be closed immediately. A possible write still requires reconciliation.
    public bool TryFailReadOnly(AttemptLease lease, string code, bool cancelled = false, EventData? finalEvent = null,
        string? replyIssue = null, (JsonElement Packet, JsonElement Approval)? retry = null, string? budgetStop = null) => Transaction(true, db =>
    {
        RecoverExpired(db);
        var risk = (long?)db.Scalar("SELECT may_write FROM turns WHERE run_id=$p0 AND turn_id=$p1 AND lease_id=$p2 AND status='active'",
            lease.RunId, lease.TurnId, lease.LeaseId);
        if (risk == null) return false;
        if (risk != 0)
            throw new InvalidOperationException("A possible write requires reconciliation.");
        if (finalEvent != null) AppendBatch(db, lease.RunId, Head(db, lease.RunId), [finalEvent], lease);
        var cause = Record(db, lease.RunId, "error.recorded", new { turnId = lease.TurnId, code,
            message = replyIssue ?? "The read-only turn stopped.",
            recovery = budgetStop ?? (replyIssue == null ? "Inspect the turn before starting another run." : "Retry this turn or stop the run.") },
            SystemActor, lease.LeaseId);
        Record(db, lease.RunId, "turn.completed", new { turnId = lease.TurnId, stopReason = cancelled ? "cancelled" : "failed" },
            SystemActor, cause);
        if (retry is { } next) PublishDispatch(db, lease.RunId, next.Packet, next.Approval);
        if (budgetStop != null) ChangeState(db, lease.RunId, "cancelled", replyIssue == null ? budgetStop : $"{replyIssue} {budgetStop}", SystemActor, cause, "budget");
        return true;
    });

    // Only the process holding exclusive ownership of the profile can fence unexpired leases.
    public void RecoverAfterTakingOwnership() => InterruptOwnedAttempts(shuttingDown: false);
    public void PauseForShutdown() => InterruptOwnedAttempts(shuttingDown: true);

    private void InterruptOwnedAttempts(bool shuttingDown) => Transaction(true, db =>
    {
        var active = db.Query("SELECT run_id, turn_id, lease_id, may_write FROM turns WHERE status='active'",
            r => (Run: r.GetString(0), Turn: r.GetString(1), Lease: r.GetString(2), Risk: r.GetBoolean(3)));
        RecoverAttempts(db, active, shuttingDown ? "cancel" : "crash", shuttingDown ? "core shutting down" : "previous core stopped");
        foreach (var run in db.Query("SELECT run_id FROM runs WHERE state='running'", r => r.GetString(0)))
            ChangeState(db, run, "paused", shuttingDown ? "core shutting down" : "previous core stopped", SystemActor);
        return 0;
    });

    public void RecoverExpired() => Transaction(true, RecoverExpired);

    private int RecoverExpired(DbSession db)
    {
        var expired = db.Query("""
            SELECT run_id,turn_id,lease_id,may_write FROM turns WHERE status='active' AND expires<=$p0 ORDER BY run_id,turn_id
            """, r => (Run: r.GetString(0), Turn: r.GetString(1), Lease: r.GetString(2), Risk: r.GetBoolean(3)), Stamp(clock.GetUtcNow()));
        RecoverAttempts(db, expired, "crash", "attempt lease expired");
        return 0;
    }

    private void RecoverAttempts(DbSession db, IEnumerable<(string Run, string Turn, string Lease, bool Risk)> attempts, string reason, string detail)
    {
        foreach (var group in attempts.GroupBy(a => a.Run))
        {
            var run = group.Key;
            // A suspended lead and worker share a single decision. Fence both, even when only the worker expired.
            if (State(db, run) == "awaiting_approval" && PendingReplyIssue(db, run) != null)
            {
                InterruptRun(db, run, "owner", false, expired: true);
                continue;
            }
            foreach (var attempt in group)
            {
                var id = Interrupt(db, run, attempt.Turn, attempt.Lease, attempt.Risk, reason);
                if (ShouldPauseInterruptedAttempt(db, run, attempt.Risk))
                    ChangeState(db, run, attempt.Risk ? "needs_reconciliation" : "paused", detail, SystemActor, id);
            }
        }
    }

    private static bool HasPendingOwnerQuestion(DbSession db, string run) => db.Scalar("""
        SELECT 1 FROM approvals WHERE run_id=$p0 AND kind='ask_human' AND turn='' AND status='pending' LIMIT 1
        """, run) != null;

    private static bool ShouldPauseInterruptedAttempt(DbSession db, string run, bool risk) => State(db, run) switch
    {
        "cancelled" or "failed" or "needs_reconciliation" => false,
        "awaiting_approval" when !risk && HasPendingOwnerQuestion(db, run) => false,
        _ => true
    };

    private string Interrupt(DbSession db, string run, string turn, string lease, bool risk, string reason) =>
        Record(db, run, "turn.interrupted", new { turnId = turn, reason, mayHaveWritten = risk }, SystemActor, lease);

    private static EventActor Owner(string ownerId) => !string.IsNullOrWhiteSpace(ownerId)
        ? new("user", ownerId) : throw new ArgumentException("Owner ID required.");

    public void Resume(string run, string ownerId) => Transaction(true, db =>
    {
        if (State(db, run) != "paused") throw new InvalidOperationException("Only a paused run can resume.");
        ChangeState(db, run, "running", "owner resumed", Owner(ownerId));
        return 0;
    });

    public void Reconcile(AttemptLease lease, Reconciliation decision, string ownerId) => Transaction(true, db =>
    {
        var run = lease.RunId;
        var owner = Owner(ownerId);
        var choice = decision switch {
            Reconciliation.AlreadyApplied => "already_applied", Reconciliation.Retry => "retry",
            Reconciliation.Stop => "stop", _ => throw new ArgumentOutOfRangeException(nameof(decision))
        };
        var id = Record(db, run, "rolecrew.turn.reconciled", new { turnId = lease.TurnId, leaseId = lease.LeaseId,
            decision = choice }, owner, lease.LeaseId);
        if (State(db, run) == "cancelled") return 0;
        if (decision == Reconciliation.Stop)
        {
            var active = db.Query("SELECT turn_id,lease_id,may_write FROM turns WHERE run_id=$p0 AND status='active' ORDER BY turn_id",
                r => (Turn: r.GetString(0), Lease: r.GetString(1), Risk: r.GetBoolean(2)), run);
            foreach (var other in active) Interrupt(db, run, other.Turn, other.Lease, other.Risk, "cancel");
            ChangeState(db, run, "cancelled", "You stopped the run during recovery.", owner, id);
        }
        else if ((long)db.Scalar("SELECT count(*) FROM turns WHERE run_id=$p0 AND status='uncertain'",run)! == 0)
        {
            ChangeState(db, run, "running", "owner reconciled interrupted writes", owner, id);
            if (HasPendingOwnerQuestion(db, run))
                ChangeState(db, run, "awaiting_approval", "The crew needs your answer to continue.", owner, id);
        }
        return 0;
    });
}

