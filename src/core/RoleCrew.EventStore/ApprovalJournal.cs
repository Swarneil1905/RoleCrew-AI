using System.Text.Json;
using RoleCrew.Domain;

namespace RoleCrew.EventStore;

public sealed partial class SqliteEventStore
{
    public JsonElement RunCreated(string run) => Transaction(false, db =>
        JsonSerializer.Deserialize<JsonElement>((string?)db.Scalar("SELECT payload FROM events WHERE run_id=$p0 AND seq=1", run)
            ?? throw new InvalidOperationException("Unknown run.")));

    public IReadOnlyList<JsonElement> PendingApprovals(string run) => Transaction(false, db =>
        db.Query("""
            SELECT e.payload FROM approvals a JOIN events e ON e.run_id=a.run_id AND e.seq=a.seq
            JOIN runs r ON r.run_id=a.run_id
            WHERE a.run_id=$p0 AND a.status='pending' AND r.state='awaiting_approval'
            AND (a.turn='' OR EXISTS (SELECT 1 FROM turns t WHERE t.run_id=a.run_id AND t.turn_id=a.turn AND t.status='active'))
            ORDER BY a.seq
            """, r => JsonSerializer.Deserialize<JsonElement>(r.GetString(0)), run));

    public bool HasCrewRule(string id) => Transaction(false, db => HasCrewRule(db, id));
    private static bool HasCrewRule(DbSession db, string id) => db.Scalar("""
        SELECT 1 FROM approvals a JOIN events e ON a.run_id=e.run_id AND a.seq=e.seq
        WHERE a.allow_rule=$p0 AND a.status='approve' AND json_extract(e.payload,'$.savableRuleId')=$p0 LIMIT 1
        """, id) != null;

    private void Decision(DbSession db, string run, string id, string decision, string? note, string? savedRule, bool automatic = false)
    {
        Record(db, run, "rolecrew.approval.decided", new { approvalId = id, decision, note, alwaysAllowRuleId = savedRule },
            automatic ? SystemActor : Owner("owner"));
    }

    // Pre-#31 pending dispatches only have a dispatch.previewed event. Backfill the
    // request in the same transaction as its first decision to keep replay valid.
    private void EnsureDispatchRequest(DbSession db, string run, string id, JsonElement request)
    {
        if (db.Scalar("SELECT 1 FROM approvals WHERE run_id=$p0 AND approval=$p1", run, id) == null)
            Record(db, run, "rolecrew.approval.requested", request, SystemActor);
    }

    public void PublishDispatch(string run, JsonElement packet, JsonElement approval, string from, JsonElement? speaker = null) => Transaction(true, db =>
    {
        if (State(db, run) != from) throw new InvalidOperationException("Run state changed before publishing the preview.");
        PublishDispatch(db, run, packet, approval, speaker);
        return 0;
    });

    // The old turn, the next speaker and the pending consent advance together across restarts.
    public void CompleteHuddleTurn(AttemptLease lease, (JsonElement Packet, JsonElement Approval, JsonElement Speaker)? next,
        string? stopReason = null, bool failed = false, JsonElement? question = null)
        => Transaction(true, db =>
    {
        RequireActive(db, lease);
        if (State(db, lease.RunId) != "running") throw new InvalidOperationException("The huddle is no longer running.");
        CompleteTurn(db, lease);
        if (question is { } request)
        {
            Record(db, lease.RunId, "rolecrew.approval.requested", request, SystemActor);
            ChangeState(db, lease.RunId, "awaiting_approval", "A huddle member repeated an earlier point. Review the question.", SystemActor);
        }
        else if (next is { } dispatch)
            PublishDispatch(db, lease.RunId, dispatch.Packet, dispatch.Approval, dispatch.Speaker);
        else
            ChangeState(db, lease.RunId, failed ? "failed" : "completed", stopReason ?? throw new ArgumentNullException(nameof(stopReason)), SystemActor, lease.LeaseId);
        return 0;
    });

    private void PublishDispatch(DbSession db, string run, JsonElement packet, JsonElement approval, JsonElement? speaker = null)
    {
        if (speaker.HasValue) Record(db, run, "rolecrew.huddle.speaker_selected", speaker.Value, SystemActor);
        Record(db, run, "rolecrew.dispatch.previewed", packet, SystemActor);
        Record(db, run, "rolecrew.approval.requested", approval, SystemActor);
        ChangeState(db, run, "awaiting_approval", "Review the dispatch preview before sending.", SystemActor);
    }

    public DispatchPreview ApproveDispatch(string id, string scope, JsonElement approval, string? savedRule, bool automatic, string? note)
        => Transaction(true, db =>
    {
        var preview = Reserve(db, id, scope);
        var run = preview.Request.RunId;
        if (State(db, run) != "awaiting_approval") throw new InvalidOperationException("Run is no longer awaiting approval.");
        var expected = approval.GetProperty("savableRuleId").GetString();
        if ((savedRule != null && expected != savedRule) || (automatic && (savedRule == null || !HasCrewRule(db, savedRule))))
            throw new InvalidOperationException("No matching saved rule for this packet.");
        EnsureDispatchRequest(db, run, id, approval);
        Decision(db, run, id, "approve", note, savedRule, automatic);
        ChangeState(db, run, "running", "Dispatch approved.", automatic ? SystemActor : Owner("owner"));
        return preview;
    });

    public void RejectDispatch(string run, string id, JsonElement approval, string? note) => Transaction(true, db =>
    {
        if (State(db, run) != "awaiting_approval") throw new InvalidOperationException("Run is no longer awaiting approval.");
        EnsureDispatchRequest(db, run, id, approval);
        Decision(db, run, id, "reject", note, null);
        ChangeState(db, run, "cancelled", "Owner rejected dispatch.", Owner("owner"));
        return 0;
    });

    public void EditApproval(string run, string id, string instruction, AttemptLease? lease,
        JsonElement previousRequest, JsonElement packet, JsonElement approval) => Transaction(true, db =>
    {
        if (State(db, run) != "awaiting_approval") throw new InvalidOperationException("Run is no longer awaiting approval.");
        if (lease != null)
        {
            RequireActive(db, lease);
            if (MayWrite(db, lease)) throw new InvalidOperationException("Reconcile the previous write before replacing this instruction.");
            Interrupt(db, run, lease.TurnId, lease.LeaseId, false, "cancel");
        }
        else EnsureDispatchRequest(db, run, id, previousRequest);
        Decision(db, run, id, "edit", instruction, null);
        Record(db, run, "message.user_posted", new { to = new[] { "assistant" }, text = instruction }, Owner("owner"));
        PublishDispatch(db, run, packet, approval);
        return 0;
    });

    public void RequestRuntimeApproval(AttemptLease lease, JsonElement request) => Transaction(true, db =>
    {
        var agent = RequireActive(db, lease);
        if (State(db, lease.RunId) != "running") throw new InvalidOperationException("Run is no longer active.");
        Record(db, lease.RunId, "rolecrew.approval.requested", request, new("agent", agent), lease.LeaseId);
        ChangeState(db, lease.RunId, "awaiting_approval", "The agent requested permission.", SystemActor);
        return 0;
    });

    public void DecideRuntimeApproval(AttemptLease lease, string id, bool approve, string? note, bool automatic = false) => Transaction(true, db =>
    {
        RequireActive(db, lease);
        if (State(db, lease.RunId) != "awaiting_approval") throw new InvalidOperationException("Run is no longer awaiting approval.");
        Decision(db, lease.RunId, id, approve ? "approve" : "reject", note, null, automatic);
        if (approve && db.Scalar("SELECT kind FROM approvals WHERE run_id=$p0 AND approval=$p1", lease.RunId, id) is "write" or "command" && !MayWrite(db, lease))
            Record(db, lease.RunId, "rolecrew.turn.write_intent", new { turnId = lease.TurnId, leaseId = lease.LeaseId }, SystemActor, lease.LeaseId);
        ChangeState(db, lease.RunId, "running", automatic ? "Approved by the crew's autonomy level." : "Owner answered the agent's request.",
            automatic ? SystemActor : Owner("owner"));
        return 0;
    });

    private static bool MayWrite(DbSession db, AttemptLease lease) =>
        (long?)db.Scalar("SELECT may_write FROM turns WHERE run_id=$p0 AND turn_id=$p1 AND lease_id=$p2",
            lease.RunId, lease.TurnId, lease.LeaseId) == 1;

    public bool FenceFailedWriter(AttemptLease lease) => Transaction(true, db =>
    {
        if (!MayWrite(db, lease) || db.Scalar("SELECT 1 FROM turns WHERE run_id=$p0 AND turn_id=$p1 AND lease_id=$p2 AND status='active'",
            lease.RunId, lease.TurnId, lease.LeaseId) == null) return false;
        var cause = Interrupt(db, lease.RunId, lease.TurnId, lease.LeaseId, true, "crash");
        ChangeState(db, lease.RunId, "needs_reconciliation", "Inspect possible writes before retrying.", SystemActor, cause);
        return true;
    });
}
