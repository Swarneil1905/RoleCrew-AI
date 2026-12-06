using RoleCrew.EventStore;

namespace RoleCrew.Engine;

public sealed partial class RunService
{
    // `to` empty means everyone. The packet policy adds the note to each addressed agent's next dispatch.
    public string PostMessage(string run, IReadOnlyList<string> to, string text)
    {
        lock (gate)
        {
            var known = Get(run).Agents.Select(a => a.AgentId).ToHashSet();
            if (to.Any(id => !known.Contains(id))) throw new ArgumentException("Unknown recipient.");
            return store.PostOwnerMessage(run, "owner", to, text);
        }
    }

    // An interrupted write cannot be inspected here, so discarding means running the step again.
    public RunView Reconcile(string run, string action)
    {
        var decision = action switch { "resume" => Reconciliation.AlreadyApplied, "stop" => Reconciliation.Stop,
            "discard_changes" => Reconciliation.Retry, _ => throw new ArgumentException("Unknown reconcile action.") };
        lock (gate)
        {
            if (store.RunState(run) != "needs_reconciliation") throw new InvalidOperationException("This run has nothing to reconcile.");
            store.ReconcileInterrupted(run, "owner", decision);
            if (decision == Reconciliation.Stop) return Get(run);
            // A fresh dispatch preview, so the owner approves the continuation like any resume.
            store.InterruptRun(run, "owner", false);
            return Resume(run);
        }
    }
}
