using RoleCrew.Domain;
using RoleCrew.Engine;
using RoleCrew.Runtimes.Fake;

namespace RoleCrew.Tests.Golden;
internal static partial class Program
{
    private static async Task RunEngineChecks()
    {
        await ApprovalChecks();
        var folder = Path.Combine(Path.GetTempPath(), "rolecrew-engine-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var dispatches = 0;
        await CommandOutputChecks();
        try
        {
            using var engine = new RunService(folder, _ => {
                Interlocked.Increment(ref dispatches);
                return new FakeRuntime(new Dictionary<string, string> { ["assistant"] = "turns: [[{text: Hello}]]" }, TimeProvider.System, () => Guid.NewGuid().ToString("N"));
            });
            var run = engine.Start("ollama:test", "workspace", "Say hello", 10000, 0);
            if (run.State != "awaiting_approval" || dispatches != 0) throw new Exception("Start dispatched before preview approval");
            var preview = engine.Preview(run.RunId);
            var store = new RoleCrew.EventStore.SqliteEventStore(Path.Combine(folder, "events.db"));
            if (store.Snapshot(run.RunId).Approvals.Single().ApprovalId != preview.PreviewId)
                throw new Exception("Dispatch consent is missing from the approval journal");
            store.PauseForShutdown();
            store.RecoverAfterTakingOwnership();
            if (engine.Get(run.RunId).State != "awaiting_approval") throw new Exception("Restart stranded pending consent");
            try { engine.Approve(preview.PreviewId, "wrong-scope"); throw new Exception("Accepted stale consent"); }
            catch (InvalidOperationException) { }
            engine.Approve(preview.PreviewId, preview.ConsentScope);
            await engine.WaitAsync(run.RunId);
            var done = engine.Get(run.RunId);
            if (done.State != "completed" || dispatches != 1) throw new Exception("Approved run did not complete once");
            if (engine.List().Single().RunId != run.RunId) throw new Exception("Run listing lost run");
            try { engine.Approve(preview.PreviewId, preview.ConsentScope); throw new Exception("Repeated approval dispatched"); }
            catch (InvalidOperationException) { }
            if (!store.Snapshot(run.RunId).Thread.Any(x => x.Text == "Hello" && x.Complete)) throw new Exception("Text was not persisted");
            var orphan = new RoleCrew.Policy.DispatchPolicy(store).Prepare(preview.Request with { RunId = "absent-run" });
            try { store.AuthorizeRun(orphan.PreviewId, orphan.ConsentScope); throw new Exception("Approved an absent run"); }
            catch (InvalidOperationException) { }
            // A failed state transition rolls back the budget charge and leaves consent unused.
            store.Reserve(orphan.PreviewId, orphan.ConsentScope);
            Console.WriteLine("PASS run preview, explicit consent, single dispatch, completed message and query/replay");
        }
        finally { Directory.Delete(folder, true); }
    }
}
