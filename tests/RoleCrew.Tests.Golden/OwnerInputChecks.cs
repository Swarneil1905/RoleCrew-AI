using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Host;
using RoleCrew.Protocol;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;
internal static partial class Program
{
    private static async Task OwnerInputChecks()
    {
        var folder = Path.Combine(Path.GetTempPath(), "rolecrew-owner-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var runtime = new InterruptRuntime(false);
        try
        {
            using var engine = new RunService(folder, _ => runtime);
            using var hostStop = new CancellationTokenSource();
            var host = new HostMethods(hostStop, new ProfileCredentials(folder), engine);
            var run = engine.Start("ollama:test", "workspace", "Continue", 50000);
            var preview = engine.Preview(run.RunId);
            engine.Approve(preview.PreviewId, preview.ConsentScope);
            await runtime.Streaming.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var lead = engine.Get(run.RunId).Agents[0].AgentId;
            var key = await host.RunsPostMessageAsync(new() { RunId = run.RunId, To = JsonSerializer.SerializeToElement("all"),
                Text = "Keep it under a page." }, default);
            if (string.IsNullOrEmpty(key.MessageId)) throw new Exception("Post returned no message id");
            await host.RunsPostMessageAsync(new() { RunId = run.RunId, To = JsonSerializer.SerializeToElement(new[] { lead }),
                Text = "Skip the appendix." }, default);
            try { await host.RunsPostMessageAsync(new() { RunId = run.RunId, To = JsonSerializer.SerializeToElement(new[] { "nobody" }),
                Text = "x" }, default); throw new Exception("Unknown recipient accepted"); }
            catch (ArgumentException) { }
            await host.RunsPauseAsync(new() { RunId = run.RunId }, default);
            engine.Resume(run.RunId);
            var packet = engine.Preview(run.RunId).Request.Packet;
            if (!packet.Contains("Keep it under a page.") || !packet.Contains("Skip the appendix."))
                throw new Exception("Owner notes did not reach the next dispatch");
            await host.RunsPauseAsync(new() { RunId = run.RunId }, default);
            engine.Resume(run.RunId);
            if (engine.Preview(run.RunId).Request.Packet.Split("[owner note ").Length != packet.Split("[owner note ").Length)
                throw new Exception("A re-prepared packet repeated an owner note");
            try { await host.RunsReconcileAsync(new() { RunId = run.RunId, Action = ReconcileAction.Resume }, default);
                throw new Exception("Reconcile accepted a run with nothing to reconcile"); }
            catch (InvalidOperationException) { }
            await host.RunsStopAsync(new() { RunId = run.RunId }, default);
            try { await host.RunsPostMessageAsync(new() { RunId = run.RunId, To = JsonSerializer.SerializeToElement("all"),
                Text = "late" }, default); throw new Exception("Ended run accepted a message"); }
            catch (InvalidOperationException) { }
        }
        finally { runtime.Release.TrySetResult(); Directory.Delete(folder, true); }
    }
}
