using RoleCrew.EventStore;

internal static partial class Program
{
    private static void StateMachineChecks()
    {
        var states = new[] { "planned", "running", "awaiting_approval", "paused", "needs_reconciliation", "completed", "failed", "cancelled" };
        var expected = new[] {
            "running awaiting_approval cancelled failed", "awaiting_approval paused needs_reconciliation completed failed cancelled",
            "running paused needs_reconciliation failed cancelled", "awaiting_approval running needs_reconciliation cancelled failed", "running cancelled", "", "", ""
        };
        for (var i = 0; i < states.Length; i++)
            foreach (var to in states)
                Check(RunStateMachine.Allows(states[i], to) == expected[i].Split(' ').Contains(to), $"transition table {states[i]} -> {to}");
        var folder = Path.Combine(Path.GetTempPath(), "rolecrew-state-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var db = Open(folder);
            db.Append("state", 0, Event("created-state", "run.created", new { crewId = "crew", crewSnapshotHash = "hash", goal = "goal", workspace = "workspace" }));
            Refuses(() => db.Transition("state", "planned", "completed", "illegal"));
            Check(db.LastSequence("state") == 1, "illegal transition commits nothing");
            var accepted = 0;
            Parallel.For(0, 12, _ => {
                try { db.Transition("state", "planned", "running", "start"); Interlocked.Increment(ref accepted); }
                catch (InvalidOperationException) { }
            });
            Check(accepted == 1 && db.LastSequence("state") == 2, "concurrent transition commits exactly once");
            db.Transition("state", "running", "awaiting_approval", "approval");
            db.Transition("state", "awaiting_approval", "running", "approved");
            db.Transition("state", "running", "paused", "pause");
            db.Resume("state", "owner");
            db.Transition("state", "running", "completed", "done");
            Refuses(() => db.Transition("state", "completed", "running", "restart"));
            Refuses(() => db.Append("state", db.LastSequence("state"), Event("escape", "run.state_changed", new { from = "completed", to = "running", reason = "bypass" })));
            Check(db.Snapshot("state").State == "completed", "terminal states cannot restart");
            Refuses(() => db.Transition("state", "completed", "completed", "duplicate"));
            db.Append("orphan", 0, Event("orphan-create", "run.created", new { crewId = "crew", crewSnapshotHash = "hash", goal = "goal", workspace = "workspace" }));
            db.Transition("orphan", "planned", "running", "start");
            db.RecoverAfterTakingOwnership();
            Check(db.Snapshot("orphan").State == "paused", "recovery pauses a crash before lease acquisition");
            db.Rebuild();
            Check(db.Snapshot("state").State == "completed", "state transitions survive replay");
        }
        finally { Directory.Delete(folder, true); }
    }
}
