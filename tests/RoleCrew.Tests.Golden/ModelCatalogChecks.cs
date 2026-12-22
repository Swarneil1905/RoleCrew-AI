using System.Net;
using System.Text;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Host;
using RoleCrew.Protocol;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;
internal static partial class Program
{
    // Hand-trimmed responses in each provider family's documented model-list shape.
    private sealed class FamilyFixtures : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            // Ollama's /api/show, trimmed: llama3.2 can call tools, gemma3 cannot, and old:1b answers 404 as an old Ollama would.
            var shown = request.RequestUri!.AbsolutePath == "/api/show" ? (await request.Content!.ReadAsStringAsync(ct)) switch {
                var b when b.Contains("llama3.2:3b") => """{"capabilities":["completion","tools"],"model_info":{"general.architecture":"llama","llama.context_length":131072}}""",
                var b when b.Contains("qwen3.5:4b") => """{"capabilities":["completion","thinking"]}""",
                var b when b.Contains("numeric:1") => """{"capabilities":["embedding"]}""",
                var b when b.Contains("gemma3:4b") => """{"capabilities":["completion","vision"],"model_info":{"gemma3.context_length":131072}}""",
                _ => null } : "";
            if (shown == null) return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"error":"not found"}""") };
            var body = shown.Length > 0 ? shown : request.RequestUri!.Host switch {
                "localhost" => """{"models":[{"name":"llama3.2:3b","size":2019393189,"details":{"family":"llama","quantization_level":"Q4_K_M"}},{"name":"gemma3:4b"},{"name":"old:1b"},{"name":"qwen3.5:4b"},{"name":"numeric:1"},{"name":"alias:1","remote_host":"https://ollama.com"},{"name":"gemma4:cloud"},{"name":"nomic-embed-text:latest"}]}""",
                "openrouter.ai" => """
                    {"data":[
                      {"id":"anthropic/claude-3.5-sonnet","name":"Anthropic: Claude 3.5 Sonnet","context_length":200000,
                       "pricing":{"prompt":"0.000003","completion":"0.000015"},
                       "architecture":{"input_modalities":["text","image"]},"supported_parameters":["tools","temperature"]},
                      {"id":"openrouter/auto","name":"Auto Router","context_length":2000000,"pricing":{"prompt":"-1","completion":"-1"}},
                      {"id":"vendor/free-model:free","name":"Free","pricing":{"prompt":"0","completion":"0"}},
                      {"id":"vendor/no-pricing","name":"No pricing"}]}
                    """,
                "api.openai.com" => """{"data":[{"id":"gpt-4o-mini-2024-07-18","object":"model"},{"id":"gpt-future-1","object":"model"}]}""",
                "api.anthropic.com" => """{"data":[{"id":"claude-3-5-haiku-20241022","display_name":"Claude 3.5 Haiku","type":"model"}]}""",
                "generativelanguage.googleapis.com" => """{"data":[{"id":"models/gemini-pro-x"}]}""",
                _ => throw new Exception("Unexpected host " + request.RequestUri.Host)
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static async Task ModelCatalogChecks()
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Path.Combine(Path.GetTempPath(), "rolecrew-models-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var credentials = new ProfileCredentials(folder);
        var providers = new[] { "openrouter", "openai", "anthropic", "gemini" };
        try
        {
            using var stop = new CancellationTokenSource();
            using var engine = new RunService(folder, _ => throw new InvalidOperationException(), credentials.Scrub);
            var fixtures = new FamilyFixtures();
            var profile = new ProfileConnections(folder, credentials.Scrub);
            var catalog = new ModelCatalog(profile, credentials.Read, fixtures);
            var host = new HostMethods(stop, credentials, engine) { Connections = new ConnectionService(profile, credentials, fixtures, catalog), Profile = profile, Catalog = catalog };
            foreach (var provider in providers)
            {
                await host.ConnectionsAddAsync(new() { Provider = provider, Endpoint = "", Label = "" }, default);
                await host.ConnectionsSetKeyAsync(new() { ConnectionId = provider, Key = "key-" + provider + "-" + new string('x', 24) }, default);
            }
            var all = (await host.ModelsListAsync(new(), default)).Models;
            ModelInfo Pick(string connection, string id) => all.Single(m => m.ConnectionId == connection && m.ModelId == id);

            var ollama = Pick("ollama", "llama3.2:3b");
            var endpoint = profile.List().Single(c => c.Provider == "ollama").Endpoint;
            Expect(catalog.DisableThinking(endpoint, "qwen3.5:4b") && !catalog.DisableThinking(endpoint, "old:1b") &&
                !catalog.DisableThinking("https://other.example", "qwen3.5:4b"), "Only a known, local thinking model gets the switch.");
            Expect(ollama.Location == ModelLocation.Local && ollama.PriceSource == PriceSource.Local && ollama.InputPerMillion == "0" && ollama.Enabled, "Ollama models are local and cost nothing to call");
            Expect(ollama is { SupportsTools: true, ContextWindow: 131072 }, "Ollama tool support and context length come from /api/show");
            Expect(Pick("ollama", "gemma3:4b") is { SupportsTools: false, SupportsVision: true, ContextWindow: 131072 }, "a model without the tools capability says so");
            Expect(Pick("ollama", "alias:1").Location == ModelLocation.Cloud && Pick("ollama", "gemma4:cloud").Location == ModelLocation.Cloud,
                "cloud tags and remote metadata are remote even on loopback");
            var remoteProfile = Directory.CreateDirectory(Path.Combine(folder, "remote-check"));
            using (var isolated = new RunService(remoteProfile.FullName, _ => throw new InvalidOperationException())
                { ConfirmLocalModel = catalog.ConfirmLocal })
            {
                var remote = isolated.Start("ollama:alias:1", "remote", "Check cloud consent", 16000, 0, null, null,
                    new RunModels("ollama", "alias:1", ModelApproval: "cloudOnly"));
                Expect(remote.State == "awaiting_approval", "a cloud alias on loopback must wait for consent");
            }
            Expect(Pick("ollama", "numeric:1") is { EmbeddingsOnly: true } &&
                Pick("ollama", "nomic-embed-text:latest").EmbeddingsOnly == true && ollama.EmbeddingsOnly != true,
                "embedding capability and known legacy embedding ids stay out of chat");
            Expect(Pick("ollama", "old:1b") is { SupportsTools: null, ContextWindow: null }, "a failed /api/show leaves the model listed with unknown capabilities");
            var sonnet = Pick("openrouter", "anthropic/claude-3.5-sonnet");
            Expect(sonnet.InputPerMillion == "3" && sonnet.OutputPerMillion == "15" && sonnet.PriceSource == PriceSource.ProviderApi && sonnet.ContextWindow == 200000
                && sonnet.SupportsTools == true && sonnet.SupportsVision == true && sonnet.Provider == "openrouter", "OpenRouter keeps the vendor prefix and converts per-token prices");
            foreach (var id in new[] { "openrouter/auto", "vendor/no-pricing" })
                Expect(Pick("openrouter", id) is { InputPerMillion: null, OutputPerMillion: null, PriceSource: PriceSource.Unknown }, id + " has an unknown price, not zero");
            Expect(Pick("openrouter", "vendor/free-model:free").InputPerMillion == "0" && Pick("openrouter", "vendor/free-model:free").PriceSource == PriceSource.ProviderApi, "a published free price stays zero");
            var mini = Pick("openai", "gpt-4o-mini-2024-07-18");
            Expect(mini.InputPerMillion == "0.15" && mini.OutputPerMillion == "0.60" && mini.PriceSource == PriceSource.Bundled && mini.PriceAsOf == "2025-01-15", "bundled prices are dated and the longest prefix wins");
            Expect(Pick("openai", "gpt-future-1") is { InputPerMillion: null, PriceSource: PriceSource.Unknown, PriceAsOf: null }, "an unlisted model stays unknown");
            Expect(Pick("anthropic", "claude-3-5-haiku-20241022") is { Name: "Claude 3.5 Haiku", PriceSource: PriceSource.Bundled }, "Anthropic uses display names and bundled prices");
            Expect(all.Any(m => m.ConnectionId == "gemini" && m.ModelId == "gemini-pro-x"), "Gemini model ids drop the models/ prefix");

            var calls = fixtures.Calls;
            await host.ModelsListAsync(new(), default);
            Expect(fixtures.Calls == calls, "the catalog is cached per connection");
            await host.ModelsListAsync(new() { ConnectionId = "openai", Refresh = true }, default);
            Expect(fixtures.Calls == calls + 1, "refresh fetches only the chosen connection");
            await host.ConnectionsTestAsync(new() { ConnectionId = "anthropic" }, default);
            Expect(fixtures.Calls == calls + 3, "a connection test refreshes its models");

            await host.ModelsSetEnabledAsync(new() { ConnectionId = "openai", ModelId = "gpt-future-1", Enabled = false }, default);
            await host.PricesSetAsync(new() { ConnectionId = "openai", ModelId = "gpt-future-1", InputPerMillion = "1.25", OutputPerMillion = "5" }, default);
            var edited = (await host.ModelsListAsync(new() { ConnectionId = "openai" }, default)).Models.Single(m => m.ModelId == "gpt-future-1");
            Expect(!edited.Enabled && edited.InputPerMillion == "1.25" && edited.OutputPerMillion == "5" && edited.PriceSource == PriceSource.User, "enabled flag and user price apply");
            await ExpectThrows<KeyNotFoundException>(() => host.ModelsSetEnabledAsync(new() { ConnectionId = "ghost", ModelId = "m", Enabled = false }, default), "unknown connection accepted");
            await ExpectThrows<KeyNotFoundException>(() => host.ModelsListAsync(new() { ConnectionId = "ghost" }, default), "unknown connection listed");

            var store = new SqliteEventStore(Path.Combine(folder, "events.db"));
            store.Rebuild();
            Expect(store.Preferences() is { Enabled.Count: 1, Prices.Count: 1 } && store.Read("profile").Any(e => e.Data.Type == "price.set"), "preferences are events and rebuild from them");
            await host.ConnectionsRemoveAsync(new() { ConnectionId = "openai" }, default);
            Expect(store.Preferences() is { Enabled.Count: 0, Prices.Count: 0 }, "removing a connection drops its preferences");
            Console.WriteLine("PASS model catalog: provider families, prefixes, unknown prices, cache, enabled flags and user prices");
        }
        finally
        {
            foreach (var provider in providers) credentials.Delete(provider);
            try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
