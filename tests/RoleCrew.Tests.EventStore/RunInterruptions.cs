using RoleCrew.EventStore;

internal static partial class Program
{
    private static void RunInterruptions()
    {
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
}
