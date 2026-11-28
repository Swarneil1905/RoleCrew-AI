using System.Net;
using System.Text;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Host;
using RoleCrew.Protocol;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;
internal static partial class Program
{
    private sealed class OllamaFixture : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            if (request.RequestUri!.AbsolutePath != "/api/chat") throw new Exception("Wrong Ollama endpoint");
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            if (body.RootElement.GetProperty("messages").GetArrayLength() != 1 ||
                body.RootElement.GetProperty("messages")[0].GetProperty("content").GetString() != "Exact packet" ||
                body.RootElement.GetProperty("options").GetProperty("num_predict").GetInt32() != 4096)
                throw new Exception("Dispatch differed from preview");
            return new(HttpStatusCode.OK) { Content = new StringContent("""
                {"model":"fixture","message":{"content":"Streamed "},"done":false}
                {"model":"fixture","message":{"content":"answer"},"done":true,"prompt_eval_count":3,"eval_count":2}
                """, Encoding.UTF8, "application/x-ndjson") };
        }
    }
    private static async Task HostModelChecks()
    {
        var folder = Path.Combine(Path.GetTempPath(), "rolecrew-host-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var fixture = new OllamaFixture();
            using var stop = new CancellationTokenSource();
            using var engine = new RunService(folder, selection => new ModelRuntime(
                new(selection.Provider, selection.Model, selection.Endpoint, selection.MaxOutputTokens), _ => ValueTask.FromResult<string?>(null), fixture));
            var host = new HostMethods(stop, new ProfileCredentials(folder), engine);
            var run = await host.RunsStartAsync(new() { CrewId = "ollama:fixture", WorkspaceId = "text-only", Goal = "Exact packet" }, default);
            var preview = await host.PreviewGetAsync(new() { PreviewId = run.RunId }, default);
            if (fixture.Calls != 0 || preview.Packet != "Exact packet") throw new Exception("Preview sent a request");
            await host.ApprovalsDecideAsync(new() { ApprovalId = preview.PreviewId, Decision = RoleCrew.Protocol.ApprovalDecision.Approve, Note = preview.ConsentScope }, default);
            await engine.WaitAsync(run.RunId);
            var complete = await host.RunsGetAsync(new() { RunId = run.RunId }, default);
            if (complete.State != RunState.Completed || fixture.Calls != 1 || (await host.RunsListAsync(new(), default)).Runs.Count != 1)
                throw new Exception("Normal Host ModelRuntime dispatch failed");
            var store = new RoleCrew.EventStore.SqliteEventStore(Path.Combine(folder, "events.db"));
            store.Rebuild();
            if (store.Snapshot(run.RunId).Approvals.Single().Note != null)
                throw new Exception("Legacy consent scope was recorded as an owner note.");
            if (store.Snapshot(run.RunId).Thread.Last().Text != "Streamed answer") throw new Exception("Stream was not persisted");
            var beforeReplay = store.LastSequence(run.RunId);
            var transcript = await host.RunsExportAsync(new() { RunId = run.RunId }, default);
            var replay = await host.RunsExportAsync(new() { RunId = run.RunId, Replay = true }, default);
            if (!File.ReadAllText(transcript.ArtifactId).Contains("Streamed answer") || replay.ReplayedTurns != 1 ||
                !File.ReadAllText(replay.ArtifactId).Contains("Streamed answer") || fixture.Calls != 1 || store.LastSequence(run.RunId) != beforeReplay)
                throw new Exception("Inspector export or offline fake-agent replay changed the recorded run.");
            var secret = "sk-proj-" + new string('Q', 32);
            var redacted = await host.RunsStartAsync(new() { CrewId = "ollama:fixture", WorkspaceId = "text-only", Goal = "Never send " + secret }, default);
            var safePreview = await host.PreviewGetAsync(new() { PreviewId = redacted.RunId }, default);
            if (safePreview.Packet!.Contains(secret) || !safePreview.Packet.Contains("[REDACTED]")) throw new Exception("Preview persisted an unsafe packet");
            var trace = await host.InspectorSpansAsync(new() { RunId = redacted.RunId, WriteLocalFile = true }, default);
            var telemetry = File.ReadAllText(trace.LocalFile!);
            if (telemetry.Contains(secret) || telemetry.Contains("Never send") || telemetry.Contains(safePreview.ConsentScope!) ||
                !trace.Spans.Any(s => s.Name == "approval" && s.EndedAt == null))
                throw new Exception("An open approval, packet or credential was exported incorrectly.");
            await host.RunsStopAsync(new() { RunId = redacted.RunId }, default);
            var expired = (await host.InspectorSpansAsync(new() { RunId = redacted.RunId }, default)).Spans.Single(s => s.Name == "approval");
            if (expired.EndedAt == null || !expired.Attributes!.Any(a => a.Key == "rolecrew.outcome" && a.Value == "expired"))
                throw new Exception("A stopped run still has a pending approval span.");
            if (store.RunSummary(redacted.RunId).Goal != safePreview.Packet || store.RunSummaries().Count != 2) throw new Exception("Summary differs from safe packet");
            await VerifyArchivedContent(folder, preview.PreviewId);
            foreach (var file in Directory.EnumerateFiles(folder))
                if (Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains(secret)) throw new Exception("Credential persisted outside events");
            Console.WriteLine("PASS Host RPC handlers enforce preview before ModelRuntime HTTP streaming and persist the response");
        }
        finally { Directory.Delete(folder, true); }
    }
}
