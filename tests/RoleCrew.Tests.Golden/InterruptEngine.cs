using System.Runtime.CompilerServices;
using RoleCrew.Domain;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Host;
using RoleCrew.Runtimes.Model;
using RoleCrew.Runtimes;

namespace RoleCrew.Tests.Golden;
internal static partial class Program
{
    private static async Task InterruptEngineChecks()
    {
        foreach (var stubborn in new[] { false, true })
        {
            var folder = Path.Combine(Path.GetTempPath(), "rolecrew-interrupt-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var runtime = new InterruptRuntime(stubborn);
            try
            {
                using var engine = new RunService(folder, _ => runtime);
                var run = engine.Start("ollama:test", "workspace", "Continue", 50000);
                var preview = engine.Preview(run.RunId);
                engine.Approve(preview.PreviewId, preview.ConsentScope);
                await runtime.Streaming.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var store = new SqliteEventStore(Path.Combine(folder, "events.db"));
                using var hostStop = new CancellationTokenSource();
                var host = new HostMethods(hostStop, new ProfileCredentials(folder), engine);
                var timer = System.Diagnostics.Stopwatch.StartNew();
                await host.RunsPauseAsync(new() { RunId = run.RunId }, default).WaitAsync(TimeSpan.FromSeconds(4));
                if (timer.Elapsed > TimeSpan.FromSeconds(3) || !runtime.Token.IsCancellationRequested)
                    throw new Exception("Pause did not cancel provider within deadline");
                var paused = store.Snapshot(run.RunId);
                if (paused.State != "paused" || !paused.Thread.Any(x => x.Text == "partial" && !x.Complete))
                    throw new Exception("Pause lost committed partial output");
                var resumed = engine.Resume(run.RunId);
                var retry = engine.Preview(run.RunId);
                if (resumed.State != "awaiting_approval" || retry.PreviewId == preview.PreviewId)
                    throw new Exception("Resume reused approval");
                try { engine.Approve(preview.PreviewId, preview.ConsentScope); throw new Exception("Old approval reused"); }
                catch (InvalidOperationException) { }
                var seq = store.LastSequence(run.RunId);
                runtime.Release.TrySetResult();
                await engine.WaitAsync(run.RunId).WaitAsync(TimeSpan.FromSeconds(4));
                if (store.LastSequence(run.RunId) != seq) throw new Exception("Late provider output changed resumed run");
                engine.Approve(retry.PreviewId, retry.ConsentScope);
                await engine.WaitAsync(run.RunId).WaitAsync(TimeSpan.FromSeconds(4));
                if (engine.Get(run.RunId).State != "completed") throw new Exception("Fresh retry approval did not dispatch");
                var stoppedRun = engine.Start("ollama:test", "workspace", "Stop before dispatch");
                await host.RunsStopAsync(new() { RunId = stoppedRun.RunId }, default);
                if (engine.Get(stoppedRun.RunId).State != "cancelled") throw new Exception("Stop failed");
            }
            finally { runtime.Release.TrySetResult(); Directory.Delete(folder, true); }
        }
        var restartFolder = Path.Combine(Path.GetTempPath(), "rolecrew-resume-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(restartFolder);
        try
        {
            string id, original;
            using (var engine = new RunService(restartFolder, _ => throw new Exception("Unexpected dispatch")))
            {
                id = engine.Start("ollama:test", "workspace", "Wait").RunId;
                original = engine.Preview(id).PreviewId;
                await engine.PauseAsync(id);
            }
            using var restarted = new RunService(restartFolder, _ => throw new Exception("Unexpected dispatch"));
            restarted.Resume(id);
            if (restarted.Preview(id).PreviewId == original || restarted.Get(id).State != "awaiting_approval")
                throw new Exception("Paused-before-dispatch restart reused consent");
        }
        finally { Directory.Delete(restartFolder, true); }
        var ttlFolder = Path.Combine(Path.GetTempPath(), "rolecrew-ttl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(ttlFolder);
        var ttlRuntime = new InterruptRuntime(true);
        try
        {
            using var engine = new RunService(ttlFolder, _ => ttlRuntime, attemptTtl: TimeSpan.FromMilliseconds(150));
            var id = engine.Start("ollama:test", "workspace", "Expire").RunId;
            var preview = engine.Preview(id);
            engine.Approve(preview.PreviewId, preview.ConsentScope);
            await ttlRuntime.Streaming.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(350);
            if (engine.Get(id).State != "paused" || !ttlRuntime.Token.IsCancellationRequested)
                throw new Exception("Unresponsive provider survived TTL");
            ttlRuntime.Release.TrySetResult();
            await engine.WaitAsync(id).WaitAsync(TimeSpan.FromSeconds(3));
            for (var i = 0; i < 12; i++)
            {
                ttlRuntime = new InterruptRuntime(true);
                var raceId = engine.Start("ollama:test", "workspace", "Race").RunId;
                var racePreview = engine.Preview(raceId);
                await Task.WhenAll(Task.Run(() => {
                    try { engine.Approve(racePreview.PreviewId, racePreview.ConsentScope); }
                    catch (InvalidOperationException) { }
                }), Task.Run(() => engine.StopAsync(raceId)));
                ttlRuntime.Release.TrySetResult();
                await engine.WaitAsync(raceId);
                if (engine.Get(raceId).State != "cancelled") throw new Exception("Approval overtook stop");
            }
        }
        finally { ttlRuntime.Release.TrySetResult(); Directory.Delete(ttlFolder, true); }
        Console.WriteLine("PASS bounded cancellation, partial replay, late-write fence and fresh retry consent");
    }

    private sealed class InterruptRuntime(bool stubborn) : IAgentRuntime, IAgentSession
    {
        public RuntimeKind Kind => RuntimeKind.Fake;
        public TaskCompletionSource Streaming { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token { get; private set; }
        public Task<RuntimeProbe> ProbeAsync(CancellationToken ct) => Task.FromResult(new RuntimeProbe(true));
        public Task<IAgentSession> StartSessionAsync(SessionStart start, CancellationToken ct) => Task.FromResult<IAgentSession>(this);
        public async IAsyncEnumerable<RuntimeEvent> SendAsync(TurnInput input, [EnumeratorCancellation] CancellationToken ct)
        {
            Token = ct;
            yield return new TextDelta(input.TurnId, "partial");
            Streaming.TrySetResult();
            if (stubborn) await Release.Task;
            else await Release.Task.WaitAsync(ct);
            yield return new TextDelta(input.TurnId, " late");
            yield return new TurnEnded(StopReason.Completed);
        }
        public Task RespondAsync(string id, ApprovalDecision decision, CancellationToken ct) => Task.CompletedTask;
        public Task CancelAsync(CancellationToken ct) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
