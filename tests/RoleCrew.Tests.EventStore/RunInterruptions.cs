using RoleCrew.EventStore;

internal static partial class Program
{
    private static void RunInterruptions()
    {
        PendingCrewQuestionRecovery();
        foreach (bool stop in new[] { false, true })
        {
            using var temp = new TemporaryFolder();
            var store = Open(temp.Path);
            store.Append(Run, 0, Creation());
            var turn = store.Acquire(Run, "t", "analyst", "packet", TimeSpan.FromMinutes(1), AttemptEffect.ReadOnly);
            store.AppendTurn(turn, store.LastSequence(Run),
                Event("start", "message.started", new { messageId = "m", turnId = "t" }, Agent),
                Event("chunk", "message.delta", new { messageId = "m", turnId = "t", text = "First result" }, Agent));
            store.InterruptRun(Run, "owner", stop);
            var seq = store.LastSequence(Run);
            store.InterruptRun(Run, "owner", stop);
            Refuses(() => store.Complete(turn));
            var reopened = Open(temp.Path);
            var snapshot = reopened.Snapshot(Run);
            Check(snapshot.LastSeq == seq && snapshot.State == (stop ? "cancelled" : "paused"),
                "duplicate interrupt is idempotent and survives restart");
            Check(snapshot.Thread.Single() is { Text: "First result", Complete: false } &&
                reopened.Read(Run).Any(item => item.Data.Type == "turn.interrupted"),
                "committed partial text and interruption are replayable");
        }
    }

    private static void PendingCrewQuestionRecovery()
    {
        foreach (var scenario in new[] { "reject", "restart", "expiry", "shutdown", "write" })
        {
            using var temp = new TemporaryFolder();
            var store = Open(temp.Path);
            store.Append(Run, 0, Creation());
            var lease = store.Acquire(Run, "ask-turn", "analyst", "packet", TimeSpan.FromMinutes(1),
                scenario == "write" ? AttemptEffect.MayWrite : AttemptEffect.ReadOnly);
            var request = System.Text.Json.JsonSerializer.SerializeToElement(new {
                approvalId = "question", turnId = (string?)null, agentId = "analyst", previewId = (string?)null,
                kind = "ask_human", detail = "Which region?", rule = "The agent is waiting for your answer.",
                files = Array.Empty<string>(), estUsd = (string?)null
            });
            store.RequestRuntimeApproval(lease, request);
            if (scenario == "reject")
            {
                store.AnswerOwnerQuestion(Run, "question", false, null);
                Refuses(() => store.Complete(lease));
                Check(Open(temp.Path).Snapshot(Run).State == "cancelled", "rejecting a live question fences the author");
                continue;
            }
            if (scenario == "shutdown") store.PauseForShutdown();
            var reopened = Open(temp.Path, scenario == "expiry" ? 100 : 0);
            reopened.RecoverAfterTakingOwnership();
            Refuses(() => reopened.Complete(lease));
            if (scenario == "write")
            {
                Check(reopened.Snapshot(Run).State == "needs_reconciliation", "possible writes take priority over pending questions");
                reopened.Reconcile(lease, Reconciliation.AlreadyApplied, "owner");
            }
            Check(reopened.Snapshot(Run).State == "awaiting_approval" && reopened.PendingApprovals(Run).Count == 1,
                "owner question remains actionable after " + scenario);
            reopened.AnswerOwnerQuestion(Run, "question", true, "West");
            Check(reopened.Snapshot(Run).State == "running", "owner answers the recovered question");
        }
    }
}
