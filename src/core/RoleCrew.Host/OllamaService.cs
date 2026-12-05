using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using RoleCrew.Engine;
using RoleCrew.Protocol;

namespace RoleCrew.Host;

/// <summary>Download and remove models on the local Ollama connection. The user starts every download; progress is recorded as profile events.</summary>
public sealed partial class OllamaService(ProfileConnections connections, ModelCatalog? catalog = null, HttpMessageHandler? handler = null)
{
    private const string Connection = "ollama";
    private static readonly TimeSpan ProgressEvery = TimeSpan.FromMilliseconds(250);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> active = new();
    private readonly HttpClient http = new(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(5) })
        { Timeout = Timeout.InfiniteTimeSpan };

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:/-]{0,127}\z")] private static partial Regex ModelName();

    public async Task PullAsync(string model, CancellationToken ct)
    {
        var target = Target(model);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (!active.TryAdd(model, stop)) throw new InvalidOperationException($"{model} is already downloading.");
        ct = stop.Token;
        try
        {
            using var request = Send(HttpMethod.Post, target, "/api/pull", new { model, stream = true });
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                throw Fail(model, response.StatusCode == System.Net.HttpStatusCode.NotFound ? "file does not exist" : await ErrorText(response, ct));
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct), Encoding.UTF8);
            var clock = Stopwatch.StartNew();
            string? lastStatus = null;
            var lastAt = TimeSpan.Zero;
            while (await reader.ReadLineAsync(ct) is { } line)
            {
                if (line.Length == 0) continue;
                using var json = JsonDocument.Parse(line);
                var root = json.RootElement;
                if (root.TryGetProperty("error", out var error)) throw Fail(model, error.GetString() ?? "");
                var status = root.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
                if (status == "success")
                {
                    connections.RecordModelEvent("model.pull_completed", new { connectionId = Connection, modelId = model });
                    if (catalog != null) await catalog.RefreshAsync(Connection, ct);
                    return;
                }
                long? completed = root.TryGetProperty("completed", out var c) && c.TryGetInt64(out var cv) ? cv : null;
                long? total = root.TryGetProperty("total", out var t) && t.TryGetInt64(out var tv) ? tv : null;
                // Ollama reports many times a second. The log keeps a progress event on a status change, every 250ms, and at the end of each layer.
                if (status.Length == 0 || (status == lastStatus && clock.Elapsed - lastAt < ProgressEvery && !(completed != null && completed == total))) continue;
                (lastStatus, lastAt) = (status, clock.Elapsed);
                connections.RecordModelEvent("model.pull_progress", new { connectionId = Connection, modelId = model,
                    status = status.Length > 200 ? status[..200] : status, completed, total });
            }
            throw Fail(model, "EOF");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            connections.RecordModelEvent("model.pull_failed", new { connectionId = Connection, modelId = model, code = "pull.cancelled", message = "Download cancelled." });
            throw;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            throw Failed(model, "provider.unreachable", $"Ollama is not running at {target.Endpoint}. Start Ollama, then try again.");
        }
        finally { active.TryRemove(model, out _); }
    }

    /// <summary>Stops a running download. The pull call then ends as cancelled and records why.</summary>
    public void CancelPull(string model)
    {
        Target(model);
        if (!active.TryGetValue(model, out var source)) throw new InvalidOperationException($"{model} is not downloading.");
        source.Cancel();
    }

    /// <summary>Ollama's state for the Local models screen. A stopped Ollama is a result with the fix, not an error.</summary>
    public async Task<OllamaStatus> ListAsync(CancellationToken ct)
    {
        var target = connections.Find(Connection) ?? throw new KeyNotFoundException("Unknown connection.");
        var endpoint = target.Endpoint.TrimEnd('/');
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            string? version = null;
            using (var response = await http.GetAsync(endpoint + "/api/version", timeout.Token))
                if (response.IsSuccessStatusCode)
                {
                    using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
                    version = json.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;
                }
            using var tags = await http.GetAsync(endpoint + "/api/tags", timeout.Token);
            if (!tags.IsSuccessStatusCode) return Stopped(endpoint, "Ollama answered with an error. Restart Ollama, then retry.");
            using var body = JsonDocument.Parse(await tags.Content.ReadAsStringAsync(timeout.Token));
            string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            var models = body.RootElement.TryGetProperty("models", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Select(m =>
                {
                    var details = m.TryGetProperty("details", out var d) ? d : default;
                    return new OllamaInstalledModel { Model = Text(m, "name") ?? Text(m, "model") ?? "", Family = Text(details, "family"),
                        ParameterSize = Text(details, "parameter_size"), Quantization = Text(details, "quantization_level"),
                        SizeBytes = m.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var n) ? n : 0, ModifiedAt = Text(m, "modified_at") };
                }).Where(m => m.Model.Length > 0).OrderBy(m => m.Model, StringComparer.Ordinal).ToArray()
                : [];
            return new() { Running = true, Version = version, Endpoint = endpoint, Message = "Ollama is running.", Models = models };
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return Stopped(endpoint, $"Ollama is not running at {endpoint}. Start Ollama, then retry.");
        }
    }

    private static OllamaStatus Stopped(string endpoint, string message) => new() { Running = false, Version = null, Endpoint = endpoint, Message = message, Models = [] };

    public async Task RemoveAsync(string model, CancellationToken ct)
    {
        var target = Target(model);
        if (active.ContainsKey(model)) throw new InvalidOperationException($"{model} is still downloading. Cancel the download first.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var request = Send(HttpMethod.Delete, target, "/api/delete", new { model });
            using var response = await http.SendAsync(request, timeout.Token);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) throw new KeyNotFoundException($"{model} is not installed.");
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"Ollama could not remove {model}. Try again in a moment.");
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException($"Ollama is not running at {target.Endpoint}. Start Ollama, then try again.");
        }
        connections.RecordModelEvent("model.removed", new { connectionId = Connection, modelId = model });
        if (catalog != null) await catalog.RefreshAsync(Connection, ct);
    }

    private ProviderConnection Target(string model)
    {
        if (!ModelName().IsMatch(model)) throw new ArgumentException("Use a model name such as llama3.2:3b.");
        return connections.Find(Connection) ?? throw new KeyNotFoundException("Unknown connection.");
    }

    private static HttpRequestMessage Send(HttpMethod method, ProviderConnection target, string path, object body) =>
        new(method, target.Endpoint.TrimEnd('/') + path) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    private static async Task<string> ErrorText(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return json.RootElement.TryGetProperty("error", out var e) ? e.GetString() ?? "" : "";
        }
        catch (JsonException) { return ""; }
    }

    // Ollama's error text can carry file paths and registry URLs, so the event keeps only the fix.
    private Exception Fail(string model, string error)
    {
        var text = error.ToLowerInvariant();
        var (code, message) = text switch
        {
            _ when text.Contains("no space left") || text.Contains("not enough space") || text.Contains("disk full") =>
                ("pull.disk_full", $"There is not enough disk space for {model}. Free up space or remove a model you no longer use, then try again."),
            _ when text.Contains("file does not exist") || text.Contains("not found") || text.Contains("manifest unknown") =>
                ("pull.not_found", $"Ollama has no model named {model}. Check the model name and try again."),
            _ when text.Contains("no such host") || text.Contains("dial tcp") || text.Contains("timeout") || text.Contains("connection") || text.Contains("eof") || text.Contains("tls") =>
                ("pull.network", "Ollama could not reach the model registry. Check your internet connection and try again."),
            _ => ("pull.failed", $"Ollama could not download {model}. Try again, and check the Ollama log if it keeps failing.")
        };
        return Failed(model, code, message);
    }

    private Exception Failed(string model, string code, string message)
    {
        connections.RecordModelEvent("model.pull_failed", new { connectionId = Connection, modelId = model, code, message });
        return new InvalidOperationException(message);
    }
}
