using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Protocol;

namespace RoleCrew.Host;

/// <summary>Models per connection with capabilities and prices. Lists are cached per connection and refreshed on test or on demand.</summary>
public sealed class ModelCatalog(ProfileConnections connections, Func<string, string?> readKey, HttpMessageHandler? handler = null)
{
    private sealed record Raw(string Id, string Name, long? Context, bool? Tools, bool? Vision, string? Input, string? Output, ModelLocation Where, bool? EmbeddingsOnly = null, bool Thinking = false);
    private readonly ConcurrentDictionary<string, IReadOnlyList<Raw>> cache = new();
    private readonly HttpClient http = new(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(5) })
        { Timeout = Timeout.InfiniteTimeSpan };

    public async Task<ModelList> ListAsync(string? connectionId, bool refresh, CancellationToken ct)
    {
        var all = connections.List();
        var chosen = connectionId == null ? all : all.Where(c => c.ConnectionId == connectionId).ToArray();
        if (connectionId != null && chosen.Count == 0) throw new KeyNotFoundException("Unknown connection.");
        var prefs = connections.Preferences();
        var models = new List<ModelInfo>();
        foreach (var connection in chosen)
        {
            if (refresh || !cache.ContainsKey(connection.ConnectionId)) await RefreshAsync(connection, ct);
            foreach (var raw in cache.GetValueOrDefault(connection.ConnectionId) ?? [])
                models.Add(Describe(connection, raw, prefs));
        }
        return new() { Models = models };
    }

    /// <summary>Called after a successful connection test so pickers see the models the test just listed.</summary>
    public async Task RefreshAsync(string connectionId, CancellationToken ct)
    {
        if (connections.Find(connectionId) is { } connection) await RefreshAsync(connection, ct);
    }

    /// <summary>Location and price source for a model, from the cached list. A model the list does not show is cloud-or-local by provider with an unknown price.</summary>
    public (ModelLocation Location, PriceSource PriceSource)? Describe(string connectionId, string modelId)
    {
        if (connections.Find(connectionId) is not { } connection) return null;
        var raw = cache.GetValueOrDefault(connectionId)?.FirstOrDefault(r => r.Id == modelId)
            ?? new Raw(modelId, modelId, null, null, null, null, null, ConnectionTarget.IsLocal(connection.Provider, connection.Endpoint, modelId) ? ModelLocation.Local : ModelLocation.Cloud);
        var info = Describe(connection, raw, connections.Preferences());
        return (info.Location, info.PriceSource);
    }

    public bool ConfirmLocal(string endpoint, string model) => connections.List().Any(connection =>
        connection.Provider == "ollama" && connection.Endpoint == endpoint &&
        cache.GetValueOrDefault(connection.ConnectionId)?.Any(m => m.Id == model && m.Where == ModelLocation.Local) == true);

    // Qwen3 supports a boolean switch. Other thinking models can require a named effort level.
    public bool DisableThinking(string endpoint, string model) =>
        model.StartsWith("qwen3", StringComparison.OrdinalIgnoreCase) && connections.List().Any(connection =>
            connection.Provider == "ollama" && connection.Endpoint == endpoint &&
            cache.GetValueOrDefault(connection.ConnectionId)?.Any(m => m.Id == model && m.Where == ModelLocation.Local && m.Thinking) == true);

    public void Forget(string connectionId) => cache.TryRemove(connectionId, out _);

    private async Task RefreshAsync(ProviderConnection connection, CancellationToken ct)
    {
        try { cache[connection.ConnectionId] = await FetchAsync(connection, ct); }
        // A provider that is down keeps its last good list; a first failure leaves the list empty.
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException && !ct.IsCancellationRequested)
        { cache.TryAdd(connection.ConnectionId, []); }
    }

    private static ModelInfo Describe(ProviderConnection connection, Raw raw, ModelPrefs prefs)
    {
        var key = (connection.ConnectionId, raw.Id);
        string? input = raw.Input, output = raw.Output, asOf = null;
        var source = input == null && output == null ? PriceSource.Unknown : PriceSource.ProviderApi;
        if (raw.Where == ModelLocation.Local) { input = output = "0"; source = PriceSource.Local; }
        else if (source == PriceSource.Unknown && BundledPrices.Find(connection.Provider, raw.Id) is { } bundled)
        { input = bundled.Input; output = bundled.Output; asOf = bundled.AsOf; source = PriceSource.Bundled; }
        if (prefs.Prices.TryGetValue(key, out var mine)) { (input, output) = mine; source = PriceSource.User; asOf = null; }
        var embeddings = raw.EmbeddingsOnly ?? raw.Id.Split('/').Last().Split(':')[0].ToLowerInvariant() switch {
            "nomic-embed-text" or "mxbai-embed-large" or "all-minilm" or "embeddinggemma" or "text-embedding-ada-002" => true,
            var name => name.StartsWith("text-embedding-", StringComparison.Ordinal)
        };
        return new() { ModelId = raw.Id, Name = raw.Name, ConnectionId = connection.ConnectionId, Provider = connection.Provider,
            Location = raw.Where, ContextWindow = raw.Context, SupportsTools = raw.Tools, SupportsVision = raw.Vision,
            InputPerMillion = input, OutputPerMillion = output, PriceSource = source, PriceAsOf = asOf,
            EmbeddingsOnly = embeddings, Enabled = prefs.Enabled.GetValueOrDefault(key, true) };
    }

    private async Task<IReadOnlyList<Raw>> FetchAsync(ProviderConnection connection, CancellationToken ct)
    {
        var local = connection.Provider == "ollama";
        var key = readKey(connection.ConnectionId);
        if (!local && key == null) return [];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, connection.Endpoint.TrimEnd('/') + (local ? "/api/tags" : "/models"));
        if (connection.Provider == "anthropic") { request.Headers.Add("x-api-key", key); request.Headers.Add("anthropic-version", "2023-06-01"); }
        else if (key != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden || !response.IsSuccessStatusCode) return [];
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
        var models = Parse(connection.Provider, connection.Endpoint, body.RootElement);
        // /api/tags says nothing about tool use or context length; /api/show does, one model at a time (QA-03).
        return local ? await Task.WhenAll(models.Select(raw => ShowAsync(connection.Endpoint, raw, timeout.Token))) : models;
    }

    private async Task<Raw> ShowAsync(string endpoint, Raw raw, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint.TrimEnd('/') + "/api/show")
            { Content = new StringContent(JsonSerializer.Serialize(new { model = raw.Id }), System.Text.Encoding.UTF8, "application/json") };
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return raw;
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var root = body.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return raw;
            bool? tools = null, vision = null, embeddings = null;
            if (root.TryGetProperty("capabilities", out var capabilities) && capabilities.ValueKind == JsonValueKind.Array)
            {
                var names = capabilities.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.String).Select(c => c.GetString()).ToHashSet();
                (tools, vision) = (names.Contains("tools"), names.Contains("vision"));
                raw = raw with { Thinking = names.Contains("thinking") };
                if (names.Contains("completion")) embeddings = false;
                else if (names.Contains("embedding")) embeddings = true;
            }
            long? context = null;
            if (root.TryGetProperty("model_info", out var info) && info.ValueKind == JsonValueKind.Object)
                foreach (var field in info.EnumerateObject())
                    if (field.Name.EndsWith(".context_length", StringComparison.Ordinal) && field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetInt64(out var length))
                    { context = length; break; }
            return raw with { Where = Remote(root) ? ModelLocation.Cloud : raw.Where, EmbeddingsOnly = embeddings, Context = context ?? raw.Context, Tools = tools ?? raw.Tools, Vision = vision ?? raw.Vision };
        }
        // An older Ollama without /api/show, or one model that fails to load, leaves that model's capabilities unknown.
        catch (Exception e) when (e is HttpRequestException or JsonException) { return raw; }
    }

    private static bool Remote(JsonElement model) =>
        (model.TryGetProperty("remote_host", out var host) && host.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(host.GetString())) ||
        (model.TryGetProperty("remote_model", out var remote) && remote.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(remote.GetString()));

    private static IReadOnlyList<Raw> Parse(string provider, string endpoint, JsonElement root)
    {
        static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        static IEnumerable<JsonElement> Items(JsonElement root, string name) =>
            root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];
        var result = new List<Raw>();
        switch (provider)
        {
            case "ollama":
                foreach (var m in Items(root, "models").Where(m => Text(m, "name") != null))
                    result.Add(new(Text(m, "name")!, Text(m, "name")!, null, null, null, null, null,
                        Remote(m) || !ConnectionTarget.IsLocal(provider, endpoint, Text(m, "name")!) ? ModelLocation.Cloud : ModelLocation.Local));
                break;
            case "openrouter":
                foreach (var m in Items(root, "data").Where(m => Text(m, "id") != null))
                {
                    var pricing = m.TryGetProperty("pricing", out var p) ? p : default;
                    var vision = m.TryGetProperty("architecture", out var a) && a.ValueKind == JsonValueKind.Object && a.TryGetProperty("input_modalities", out var mods) && mods.ValueKind == JsonValueKind.Array
                        ? mods.EnumerateArray().Any(x => x.GetString() == "image") : (bool?)null;
                    var tools = m.TryGetProperty("supported_parameters", out var sp) && sp.ValueKind == JsonValueKind.Array
                        ? sp.EnumerateArray().Any(x => x.GetString() == "tools") : (bool?)null;
                    result.Add(new(Text(m, "id")!, Text(m, "name") ?? Text(m, "id")!,
                        m.TryGetProperty("context_length", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt64() : null, tools, vision,
                        PerMillion(Text(pricing, "prompt")), PerMillion(Text(pricing, "completion")), ModelLocation.Cloud));
                }
                break;
            default:
                foreach (var m in Items(root, "data").Where(m => Text(m, "id") != null))
                {
                    var id = Text(m, "id")!;
                    if (id.StartsWith("models/", StringComparison.Ordinal)) id = id["models/".Length..];
                    result.Add(new(id, Text(m, "display_name") ?? id, null, null, null, null, null, ModelLocation.Cloud));
                }
                break;
        }
        return result;
    }

    /// <summary>OpenRouter publishes dollars per token as text; scale to dollars per million without binary rounding. Missing or negative (dynamic) prices stay unknown.</summary>
    internal static string? PerMillion(string? perToken)
    {
        if (!decimal.TryParse(perToken, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) || value < 0) return null;
        var scaled = value * 1_000_000m;
        return scaled.ToString("0.#########", CultureInfo.InvariantCulture);
    }
}
