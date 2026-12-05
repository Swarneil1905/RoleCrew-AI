using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Protocol;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Host;

/// <summary>Provider connections: list, add, test and remove. Keys stay in the credential vault and never leave this class.</summary>
public sealed class ConnectionService(ProfileConnections connections, ProfileCredentials credentials, HttpMessageHandler? handler = null, ModelCatalog? catalog = null)
{
    private static readonly Dictionary<string, string> Names = new() {
        ["ollama"] = "Ollama", ["openrouter"] = "OpenRouter", ["openai"] = "OpenAI", ["anthropic"] = "Anthropic",
        ["gemini"] = "Gemini", ["deepseek"] = "DeepSeek", ["kimi"] = "Kimi" };
    private static string Name(string provider) => Names.GetValueOrDefault(provider, provider);
    private readonly HttpClient http = new(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(5) })
        { Timeout = Timeout.InfiniteTimeSpan };

    private string? Changed(string connectionId) => credentials.Read(connectionId) == null ? null
        : connections.KeyChangedAt(connectionId)?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    public ConnectionList List() => new() { Connections = connections.List()
        .Select(c => new ConnectionSummary { ConnectionId = c.ConnectionId, Provider = c.Provider, Endpoint = c.Endpoint,
            CredentialStored = credentials.Read(c.ConnectionId) != null, CredentialChangedAt = Changed(c.ConnectionId) }).ToArray() };

    public ConnectionSummary Add(AddConnection p)
    {
        var provider = ModelProviders.All.SingleOrDefault(x => x.Id == p.Provider) ?? throw new ArgumentException("Unknown model provider.");
        var endpoint = string.IsNullOrWhiteSpace(p.Endpoint) ? provider.Endpoint : p.Endpoint.Trim().TrimEnd('/');
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            (uri.Scheme != "https" && !(provider.Id == "ollama" && uri.Scheme == "http")))
            throw new ArgumentException("Use HTTPS for cloud providers and an endpoint without credentials, query or fragment.");
        var label = string.IsNullOrWhiteSpace(p.Label) ? Name(provider.Id) : p.Label.Trim();
        var added = connections.Add(provider.Id, endpoint, label);
        return new() { ConnectionId = added.ConnectionId, Provider = added.Provider, Endpoint = added.Endpoint, CredentialStored = credentials.Read(added.ConnectionId) != null, CredentialChangedAt = Changed(added.ConnectionId) };
    }

    public void SetKey(string connectionId, string key)
    {
        if (connections.Find(connectionId) == null) throw new KeyNotFoundException("Unknown connection.");
        credentials.Write(connectionId, key);
        connections.RecordKeySet(connectionId);
    }

    public void Remove(string connectionId)
    {
        connections.Remove(connectionId);
        credentials.Delete(connectionId);
        catalog?.Forget(connectionId);
    }

    public async Task<ConnectionTest> TestAsync(string connectionId, CancellationToken ct)
    {
        var connection = connections.Find(connectionId) ?? throw new KeyNotFoundException("Unknown connection.");
        var name = Name(connection.Provider);
        var result = await Probe(connection, name, ct);
        // The recorded message is the same fix text the owner sees; it never contains the key.
        connections.RecordTest(connectionId, result.Reachable, result.ModelCount, result.Message);
        if (catalog != null && result.Reachable) await catalog.RefreshAsync(connectionId, ct);
        return result;
    }

    private async Task<ConnectionTest> Probe(ProviderConnection connection, string name, CancellationToken ct)
    {
        static ConnectionTest Fail(string code, string message) => new() { Reachable = false, Message = message, ModelCount = 0, Code = code };
        var local = connection.Provider == "ollama";
        var key = credentials.Read(connection.ConnectionId);
        if (!local && key == null) return Fail("provider.auth", $"{name} needs a key. Add it in Models.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, connection.Endpoint.TrimEnd('/') + (local ? "/api/tags" : "/models"));
            if (connection.Provider == "anthropic") { request.Headers.Add("x-api-key", key); request.Headers.Add("anthropic-version", "2023-06-01"); }
            else if (key != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return Fail("provider.auth", $"{name} rejected the key. Replace it in Models.");
            if (!response.IsSuccessStatusCode)
                return Fail("provider.unavailable", $"{name} answered with an error ({(int)response.StatusCode}). Try again in a moment.");
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
            var count = body.RootElement.ValueKind == JsonValueKind.Object &&
                body.RootElement.TryGetProperty(local ? "models" : "data", out var list) && list.ValueKind == JsonValueKind.Array ? list.GetArrayLength() : 0;
            return new() { Reachable = true, ModelCount = count, Message = $"{name} is reachable with {count} model{(count == 1 ? "" : "s")}." };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException)
        {
            return Fail("provider.unreachable", local
                ? "Ollama is not running at " + connection.Endpoint + ". Start Ollama, then test again."
                : $"Could not reach {name}. Check your network connection.");
        }
    }
}
