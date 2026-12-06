using RoleCrew.EventStore;

internal static partial class Program
{
    private static void OwnerInput()
    {
        using var temp = new TemporaryFolder();
        var goal = Event("goal", "message.user_posted", new { to = new[] { "analyst" }, text = "Review sales" });
        var solo = Path.Combine(temp.Path, "solo");
        Directory.CreateDirectory(solo);
        var store = Open(solo);
        store.Append(Run, 0, [.. Creation(), goal]);
        Check(store.UndeliveredNotes(Run, "analyst").Count == 0, "the goal itself is never an owner note");
        store.PostOwnerMessage(Run, "owner", null, " keep it short ");
        store.PostOwnerMessage(Run, "owner", ["analyst"], "check refunds");
        store.PostOwnerMessage(Run, "owner", ["reviewer"], "not for you");
        var notes = store.UndeliveredNotes(Run, "analyst");
        Check(notes.Select(n => n.Text).SequenceEqual(["keep it short", "check refunds"]), "notes reach everyone or the named agent, once trimmed");
        Check(store.UndeliveredNotes(Run, "reviewer").Select(n => n.Text).SequenceEqual(["keep it short", "not for you"]),
            "an agent never sees a note addressed to someone else");
        var lease = store.Acquire(Run, "t1", "analyst", "preview", TimeSpan.FromSeconds(30), AttemptEffect.ReadOnly);
        Check(store.UndeliveredNotes(Run, "analyst").Count == 0, "a started turn delivers what was posted before it");
        store.PostOwnerMessage(Run, "owner", null, "later");
        Check(store.UndeliveredNotes(Run, "analyst").Single().Text == "later", "a note posted mid-turn waits for the next turn");
        Check(Throws(() => store.PostOwnerMessage(Run, "owner", null, "   ")), "a blank message is refused");
        Check(Throws(() => store.PostOwnerMessage(Run, "owner", null, new string('x', 8001))), "an oversized message is refused");
        store.Complete(lease);
        store.InterruptRun(Run, "owner", true);
        Refuses(() => store.PostOwnerMessage(Run, "owner", null, "too late"));

        var risky = Path.Combine(temp.Path, "risky");
        Directory.CreateDirectory(risky);
        var w = Open(risky);
        w.Append(Run, 0, Creation());
        w.Acquire(Run, "write", "analyst", "preview", TimeSpan.FromSeconds(30), AttemptEffect.MayWrite);
        w.InterruptRun(Run, "owner", false);
        Check(w.Snapshot(Run).State == "needs_reconciliation", "an interrupted write waits for the owner");
        Check(w.ReconcileInterrupted(Run, "owner", Reconciliation.Retry), "reconcile finds the interrupted write");
        Check(w.Snapshot(Run).State == "running", "retrying an interrupted write returns the run to running");
        var stopped = Path.Combine(temp.Path, "stopped");
        Directory.CreateDirectory(stopped);
        var s = Open(stopped);
        s.Append(Run, 0, Creation());
        s.Acquire(Run, "write", "analyst", "preview", TimeSpan.FromSeconds(30), AttemptEffect.MayWrite);
        s.InterruptRun(Run, "owner", false);
        s.ReconcileInterrupted(Run, "owner", Reconciliation.Stop);
        Check(s.Snapshot(Run).State == "cancelled", "stopping at reconciliation cancels the run");
    }

    private static bool Throws(Action work)
    {
        try { work(); return false; }
        catch (ArgumentException) { return true; }
    }
}
