using System.IO.Pipelines;
using System.Net;
using System.Text;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Host;
using RoleCrew.Protocol;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;
internal static partial class Program
{
    // Answers the three Ollama endpoints the pull and remove calls use. The model name picks the scenario.
    private sealed class PullFixture : HttpMessageHandler
    {
        public string? Removed;
        public int Pulls;
        public bool Offline;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Offline && request.Method == HttpMethod.Get) throw new HttpRequestException("connection refused");
            if (request.RequestUri!.AbsolutePath == "/api/version") return Json(HttpStatusCode.OK, """{"version":"0.5.7"}""");
            if (request.RequestUri.AbsolutePath == "/api/show") return Json(HttpStatusCode.OK, """{"capabilities":["completion","tools"]}""");
            if (request.RequestUri.AbsolutePath == "/api/tags")
                return Json(HttpStatusCode.OK, """{"models":[{"name":"tiny:1b","size":1234567,"modified_at":"2026-12-01T10:00:00Z","details":{"family":"llama","parameter_size":"1B","quantization_level":"Q4_0"}},{"name":"bare:1b"}]}""");
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var model = body.RootElement.GetProperty("model").GetString()!;
            if (request.RequestUri.AbsolutePath == "/api/delete")
            {
                if (model == "ghost:1b") return Json(HttpStatusCode.NotFound, """{"error":"model 'ghost:1b' not found"}""");
                Removed = model;
                return Json(HttpStatusCode.OK, "");
            }
            Pulls++;
            if (model == "down:1b") throw new HttpRequestException("connection refused");
            var pipe = new Pipe();
            _ = Task.Run(async () =>
            {
                async Task Line(string json) => await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(json + "\n"));
                try
                {
                    await Line("""{"status":"pulling manifest"}""");
                    switch (model)
                    {
                        case "tiny:1b":
                            foreach (var digest in new[] { "aaa", "bbb" })
                                for (var i = 1; i <= 20; i++)
                                    await Line($$"""{"status":"pulling {{digest}}","digest":"sha256:{{digest}}","total":20000,"completed":{{i * 1000}}}""");
                            await Line("""{"status":"verifying sha256 digest"}""");
                            await Line("""{"status":"success"}""");
                            break;
                        case "slow:1b":
                            await Line("""{"status":"pulling aaa","digest":"sha256:aaa","total":1000000,"completed":10}""");
                            await Task.Delay(Timeout.Infinite, ct);
                            break;
                        case "huge:70b":
                            await Line("""{"status":"pulling aaa","digest":"sha256:aaa","total":9000000000,"completed":4096}""");
                            await Line("""{"error":"write C:\\Users\\me\\.ollama\\models\\blobs\\x: There is not enough space on the disk."}""");
                            break;
                        case "offline:1b":
                            await Line("""{"error":"pull model manifest: Get \"https://registry.ollama.ai/v2/library/offline/manifests/1b\": dial tcp: lookup registry.ollama.ai: no such host"}""");
                            break;
                        default:
                            await Line("""{"error":"pull model manifest: file does not exist"}""");
                            break;
                    }
                    await pipe.Writer.CompleteAsync();
                }
                catch (OperationCanceledException) { await pipe.Writer.CompleteAsync(); }
            }, CancellationToken.None);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(pipe.Reader.AsStream()) };
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private static async Task OllamaPullChecks()
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Path.Combine(Path.GetTempPath(), "rolecrew-pull-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            using var stop = new CancellationTokenSource();
            var credentials = new ProfileCredentials(folder);
            using var engine = new RunService(folder, _ => throw new InvalidOperationException(), credentials.Scrub);
            var fixture = new PullFixture();
            var profile = new ProfileConnections(folder, credentials.Scrub);
            var catalog = new ModelCatalog(profile, credentials.Read, fixture);
            var host = new HostMethods(stop, credentials, engine) { Connections = new ConnectionService(profile, credentials, fixture, catalog), Profile = profile, Catalog = catalog,
                Ollama = new OllamaService(profile, catalog, fixture) };
            var store = new SqliteEventStore(Path.Combine(folder, "events.db"));
            List<StoredEvent> Events(string prefix) => store.Read("profile").Where(e => e.Data.Type.StartsWith(prefix, StringComparison.Ordinal)).ToList();
            static async Task<bool> Eventually(Func<bool> check)
            {
                for (var i = 0; i < 100 && !check(); i++) await Task.Delay(20);
                return check();
            }

            // A full pull: progress is throttled, ends with one completed event and the model is listed afterwards.
            await host.OllamaPullAsync(new() { Model = "tiny:1b" }, default);
            var progress = Events("model.pull_progress");
            Expect(progress.Count is >= 2 and < 20, "a burst of progress lines becomes a handful of events, not one per line: " + progress.Count);
            Expect(progress.All(e => e.Data.Payload.GetProperty("modelId").GetString() == "tiny:1b" && e.Data.Payload.GetProperty("connectionId").GetString() == "ollama"), "progress names the model and the connection");
            Expect(progress.Any(e => e.Data.Payload.GetProperty("completed").ValueKind == JsonValueKind.Number && e.Data.Payload.GetProperty("completed").GetInt64() == e.Data.Payload.GetProperty("total").GetInt64()), "the last chunk of a layer is always reported");
            Expect(Events("model.pull_completed").Count == 1 && Events("model.pull_failed").Count == 0, "one completed event, no failure");
            Expect((await host.ModelsListAsync(new() { ConnectionId = "ollama" }, default)).Models.Any(m => m.ModelId == "tiny:1b"), "a pulled model shows up in the catalog");

            // Failures become events with a message that names the fix.
            async Task Fails(string model, string code, string fix)
            {
                var before = Events("model.pull_failed").Count;
                await ExpectThrows<InvalidOperationException>(() => host.OllamaPullAsync(new() { Model = model }, default), model + " pull did not fail");
                var failed = Events("model.pull_failed");
                Expect(failed.Count == before + 1, model + " failure was not recorded");
                var payload = failed[^1].Data.Payload;
                Expect(payload.GetProperty("code").GetString() == code && payload.GetProperty("message").GetString()!.Contains(fix), model + " mapped to " + code + ": " + payload);
            }
            await Fails("huge:70b", "pull.disk_full", "Free up space");
            await Fails("offline:1b", "pull.network", "internet connection");
            await Fails("nothing:1b", "pull.not_found", "Check the model name");
            await Fails("down:1b", "provider.unreachable", "Start Ollama");

            // Cancel: progress shows up while the pull runs, a second pull of the same model is refused, cancel stops it.
            using var cancel = new CancellationTokenSource();
            var slow = host.OllamaPullAsync(new() { Model = "slow:1b" }, cancel.Token);
            Expect(await Eventually(() => Events("model.pull_progress").Any(e => e.Data.Payload.GetProperty("modelId").GetString() == "slow:1b")), "progress did not reach the event stream within 2s");
            await ExpectThrows<InvalidOperationException>(() => host.OllamaPullAsync(new() { Model = "slow:1b" }, default), "a second pull of the same model started");
            cancel.Cancel();
            await ExpectThrows<OperationCanceledException>(() => slow, "cancel did not stop the pull");
            Expect(Events("model.pull_failed").Last().Data.Payload.GetProperty("code").GetString() == "pull.cancelled", "a cancelled pull records why it stopped");
            var started = fixture.Pulls;
            using var again = new CancellationTokenSource();
            var retry = host.OllamaPullAsync(new() { Model = "slow:1b" }, again.Token);
            Expect(await Eventually(() => fixture.Pulls == started + 1), "a cancelled pull can start again");
            again.Cancel();
            await ExpectThrows<OperationCanceledException>(() => retry, "second cancel did not stop the pull");

            // The Local models screen: status, version and installed models with their details.
            Expect((await host.OllamaLastAsync(new(), default)).CheckedAt == null, "before any check there is no last Ollama status");
            var status = await host.OllamaListAsync(new(), default);
            var kept = await host.OllamaLastAsync(new(), default);
            Expect(status.CheckedAt != null && kept.CheckedAt == status.CheckedAt && kept.Models.Count == status.Models.Count, "the last Ollama status is kept with its time");
            Expect(status.Running && status.Version == "0.5.7" && status.Endpoint == "http://localhost:11434", "Ollama status reports the version and endpoint");
            var tiny = status.Models.Single(m => m.Model == "tiny:1b");
            Expect(tiny.Family == "llama" && tiny.ParameterSize == "1B" && tiny.Quantization == "Q4_0" && tiny.SizeBytes == 1234567 && tiny.ModifiedAt == "2026-12-01T10:00:00Z", "installed model details come through");
            var bare = status.Models.Single(m => m.Model == "bare:1b");
            Expect(bare.Family == null && bare.Quantization == null && bare.SizeBytes == 0, "a model without details is still listed");
            fixture.Offline = true;
            var stopped = await host.OllamaListAsync(new(), default);
            Expect(!stopped.Running && stopped.Models.Count == 0 && stopped.Message.Contains("Start Ollama, then retry"), "a stopped Ollama is a result with the fix, not an error");
            fixture.Offline = false;

            // Cancel by name: the running pull ends as cancelled; cancelling something not running is refused.
            var running = host.OllamaPullAsync(new() { Model = "slow:1b" }, default);
            Expect(await Eventually(() => Events("model.pull_progress").Count(e => e.Data.Payload.GetProperty("modelId").GetString() == "slow:1b") >= 3), "third slow pull did not start");
            await host.OllamaCancelPullAsync(new() { Model = "slow:1b" }, default);
            await ExpectThrows<OperationCanceledException>(() => running, "cancel by name did not stop the pull");
            Expect(Events("model.pull_failed").Last().Data.Payload.GetProperty("code").GetString() == "pull.cancelled", "cancel by name records why it stopped");
            await ExpectThrows<InvalidOperationException>(() => host.OllamaCancelPullAsync(new() { Model = "slow:1b" }, default), "cancelling a pull that is not running succeeded");

            // Bad names never reach Ollama.
            var calls = fixture.Pulls;
            await ExpectThrows<ArgumentException>(() => host.OllamaPullAsync(new() { Model = "bad name; rm" }, default), "a model name with spaces was accepted");
            Expect(fixture.Pulls == calls, "a refused name reached Ollama");

            // Remove: the call reaches Ollama, is an event, and a missing model gets a plain message.
            await host.OllamaRemoveAsync(new() { Model = "tiny:1b" }, default);
            Expect(fixture.Removed == "tiny:1b" && Events("model.removed").Count == 1, "remove reaches Ollama and is recorded");
            await ExpectThrows<KeyNotFoundException>(() => host.OllamaRemoveAsync(new() { Model = "ghost:1b" }, default), "removing a missing model succeeded");

            // The log is the record: every pull event is on the profile stream and survives a rebuild.
            store.Rebuild();
            Expect(Events("model.").Count > 0 && store.Connections().Select(c => c.ConnectionId).SequenceEqual(["ollama"]), "pull events rebuild without touching connections");
            Console.WriteLine("PASS ollama pull, list and remove: throttled progress events, error mapping, cancel, status, duplicate and bad-name refusal");
        }
        finally
        {
            try
            {
                foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(folder, true);
            }
            catch (IOException) { }
        }
    }
}
