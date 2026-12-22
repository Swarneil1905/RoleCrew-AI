using System.Text.Json;

namespace RoleCrew.EventStore;

// Owner questions asked between turns (no attempt lease), such as a stalled crew. They are plain
// journal rows, so a restarted core finds them again and approvals.decide can still answer them.
public sealed partial class SqliteEventStore
{
    public void RequestOwnerQuestion(string run, JsonElement request, params EventData[] ledgerEvents) => Transaction(true, db =>
    {
        if (State(db, run) != "running" || db.Scalar("SELECT 1 FROM turns WHERE run_id=$p0 AND status IN ('active','uncertain')", run) != null)
            throw new InvalidOperationException("The run must be between turns to ask the owner.");
        if (ledgerEvents.Length > 0) AppendBatch(db, run, Head(db, run), ledgerEvents, null);
        Record(db, run, "rolecrew.approval.requested", request, SystemActor);
        ChangeState(db, run, "awaiting_approval", "The crew needs your answer to continue.", SystemActor);
        return 0;
    });

    // A manual pause expires the displayed card. Resume issues a fresh question for the same next packet.
    public bool RestoreHuddleQuestion(string run) => Transaction(true, db =>
    {
        if (State(db, run) != "paused") return false;
        var request = (string?)db.Scalar("""
            SELECT json_set(payload,'$.approvalId',$p1) FROM (
                SELECT a.kind,a.turn,a.status,e.payload FROM approvals a JOIN events e ON e.run_id=a.run_id AND e.seq=a.seq
                WHERE a.run_id=$p0 ORDER BY a.seq DESC LIMIT 1
            ) WHERE kind='ask_human' AND turn='' AND status='expired'
            """, run, nextEventId());
        if (request == null) return false;
        Record(db, run, "rolecrew.approval.requested", JsonSerializer.Deserialize<JsonElement>(request), SystemActor);
        ChangeState(db, run, "awaiting_approval", "Answer the repeated-point question to continue the huddle.", Owner("owner"));
        return true;
    });

    // Check eligibility, apply the approved files and append the owner's decision under one
    // writer lock. A second request sees "accepted" before it can touch the folder.
    public void Accept(string run, Func<string?, IReadOnlyList<AppliedChange>, string> apply) => Transaction(true, db =>
    {
        var state = State(db, run);
        var last = db.Query("""
            SELECT json_extract(payload,'$.reason'),json_extract(payload,'$.detail') FROM events
            WHERE run_id=$p0 AND type='rolecrew.run.ended' ORDER BY seq DESC LIMIT 1
            """, r => (Reason: r.GetString(0), Detail: r.GetString(1)), run).SingleOrDefault();
        if (last.Reason == "accepted") throw new InvalidOperationException("You already accepted this run.");
        var changes = AppliedChanges(db, run);
        var finished = state == "completed" && last.Reason == "crew_finished";
        var canKeep = state is "completed" or "cancelled" or "failed" &&
            last.Reason is "round_limit" or "budget" or "stalled" or "owner_stopped" or "failed" && changes.Count > 0;
        if (!finished && !canKeep) throw new InvalidOperationException("This run has no finished result or approved changes to keep.");
        var detail = apply(finished ? null : last.Detail, changes);
        Record(db, run, "rolecrew.run.ended", new { reason = "accepted", detail }, Owner("owner"));
        return 0;
    });

    public (string Run, string Kind, string Status)? FindApproval(string id) => Transaction(false, db =>
        db.Query("SELECT run_id,kind,status FROM approvals WHERE approval=$p0",
            r => (Run: r.GetString(0), Kind: r.GetString(1), Status: r.GetString(2)), id) is [var row]
            ? ((string Run, string Kind, string Status)?)row : null);

    public IReadOnlyList<string> AnswersAfterPreview(string run, string previewId) => Transaction(false, db =>
        db.Query("""
            SELECT COALESCE(note, '') FROM approvals WHERE run_id=$p0 AND kind='ask_human'
            AND turn='' AND status='approve' AND seq > (
                SELECT seq FROM events WHERE run_id=$p0 AND type='rolecrew.dispatch.previewed'
                AND json_extract(payload,'$.previewId')=$p1)
            ORDER BY seq
            """, row => row.GetString(0), run, previewId));

    // Approve resumes the run; reject cancels it. The owner's words join the thread for the lead.
    public void AnswerOwnerQuestion(string run, string id, bool approve, string? note,
        JsonElement? nextPacket = null, JsonElement? nextApproval = null, JsonElement? speaker = null, string? stopReason = null, string? end = null) => Transaction(true, db =>
    {
        if (State(db, run) != "awaiting_approval") throw new InvalidOperationException("This question is no longer waiting for you.");
        Decision(db, run, id, approve ? "approve" : "reject", note, null);
        if (!approve)
        {
            InterruptRun(db, run, "owner", stop: true, end: end);
            return 0;
        }
        if (!string.IsNullOrWhiteSpace(note))
            Record(db, run, "message.user_posted", new { to = new[] { "assistant" }, text = note }, Owner("owner"));
        ChangeState(db, run, "running", "Owner answered the crew.", Owner("owner"));
        if (stopReason != null) ChangeState(db, run, "completed", stopReason, SystemActor, end: "budget");
        else if (nextPacket is { } packet && nextApproval is { } approval) PublishDispatch(db, run, packet, approval, speaker);
        return 0;
    });
}
