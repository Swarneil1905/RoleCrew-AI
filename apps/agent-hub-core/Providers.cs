using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LocalMind.AgentHub.Core;

/// <summary>A provider the owner can choose: where it lives, who runs it, which wire format it speaks, and a plain note about what a call to it is.</summary>
public sealed record ProviderProfile(string Id, string Label, string Family, string Endpoint, string Company, string Region, string Note, string? AltEndpoint = null, string? AltLabel = null)
{
    public bool Cloud => Id != "ollama";
}

public static class Providers
{
    public static readonly IReadOnlyList<ProviderProfile> All =
    [
        new("ollama", "Ollama", "ollama", "http://localhost:11434", "Ollama (on this computer)", "this computer", "Runs on this computer. Nothing leaves it unless you point it at another machine."),
        new("openrouter", "OpenRouter", "openai", "https://openrouter.ai/api/v1", "OpenRouter", "gateway", "A gateway that routes to other providers; the answer says which one served it."),
        new("openai", "OpenAI", "openai", "https://api.openai.com/v1", "OpenAI", "global", "Direct calls to OpenAI's API, charged by OpenAI to the account that owns the key."),
        new("anthropic", "Anthropic", "anthropic", "https://api.anthropic.com/v1", "Anthropic", "global", "Direct calls to Anthropic's Messages API, charged by Anthropic to the account that owns the key."),
        new("gemini", "Gemini", "openai", "https://generativelanguage.googleapis.com/v1beta/openai", "Google (Gemini API)", "global", "Google's Gemini API through its OpenAI-compatible endpoint, charged to the Google account that owns the key."),
        new("deepseek", "DeepSeek", "openai", "https://api.deepseek.com", "DeepSeek", "global", "Direct calls to DeepSeek's API, charged by DeepSeek to the account that owns the key."),
        new("kimi", "Kimi", "openai", "https://api.moonshot.ai/v1", "Moonshot AI (Kimi API)", "global (api.moonshot.ai)",
            "Ordinary Kimi API calls to the Moonshot AI platform, charged per token to the account that owns the key. This is not Kimi Code, the Kimi app or a subscription plan.",
            "https://api.moonshot.cn/v1", "Kimi (China endpoint)"),
    ];

    public static ProviderProfile? Of(string id) => All.FirstOrDefault(p => p.Id == id);
    public static bool Known(string id) => Of(id) != null;
    public static string Label(string id) => Of(id)?.Label ?? id;
    public static string Names => string.Join(", ", All.Select(p => p.Label));
}

/// <summary>
/// Anthropic's Messages API: x-api-key, a version header, streamed events (message_start, content blocks, message_delta, message_stop). The key comes from the vault for each call.
/// </summary>
public sealed class AnthropicClient(string endpoint, Func<string?> key) : IModelClient
{
    private readonly string baseUrl = endpoint.TrimEnd('/');
    public string Provider => "anthropic";
    public const string Version = "2023-06-01";

    private HttpRequestMessage Request(HttpMethod method, string path, JsonNode? body = null)
    {
        var m = new HttpRequestMessage(method, baseUrl + path);
        if (key() is { Length: > 0 } k) m.Headers.Add("x-api-key", k);
        else throw new ModelException("auth", Recovery.MissingKey(), true);
        m.Headers.Add("anthropic-version", Version);
        if (body != null) m.Content = OllamaClient.Json(body);
        return m;
    }

    public async Task<IReadOnlyList<DiscoveredModel>> ListModelsAsync(CancellationToken ct)
    {
        using var http = ModelHttp.Client(TimeSpan.FromSeconds(20));
        HttpResponseMessage r;
        try { r = await http.SendAsync(Request(HttpMethod.Get, "/models?limit=100"), ct); }
        catch (HttpRequestException e) { throw ModelHttp.Unreachable(e); }
        using (r)
        {
            string body = await r.Content.ReadAsStringAsync(ct);
            if (!r.IsSuccessStatusCode) throw ModelHttp.Status(r, body);
            var list = new List<DiscoveredModel>();
            foreach (var m in JsonNode.Parse(body)?["data"]?.AsArray() ?? [])
            {
                string? id = m?["id"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(id)) continue;
                // Only what the listing reports. A listing that is silent about tools or images does not establish either.
                bool? vision = m?["capabilities"]?["image_input"]?["supported"]?.GetValue<bool>();
                list.Add(new(id, new(true, true, null, vision)));
            }
            return list;
        }
    }

    public async Task<ChatResult> ChatAsync(ChatRequest request, Action<string> onToken, CancellationToken ct)
    {
        var messages = new JsonArray(); var system = new StringBuilder();
        foreach (var m in request.Messages)
        {
            if (m.Role == "system") { if (system.Length > 0) system.Append("\n\n"); system.Append(m.Content); continue; }
            if (m.Role == "tool") { messages.Add(new JsonObject { ["role"] = "user", ["content"] = new JsonArray(new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = m.ToolCallId, ["content"] = m.Content }) }); continue; }
            var content = new JsonArray();
            foreach (var i in m.Images ?? []) content.Add(new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = i.Mime, ["data"] = Convert.ToBase64String(i.Bytes) } });
            if (m.Content.Length > 0) content.Add(new JsonObject { ["type"] = "text", ["text"] = m.Content });
            foreach (var c in m.ToolCalls ?? []) content.Add(new JsonObject { ["type"] = "tool_use", ["id"] = c.Id, ["name"] = c.Name, ["input"] = JsonNode.Parse(c.Arguments.Length == 0 ? "{}" : c.Arguments) });
            messages.Add(new JsonObject { ["role"] = m.Role == "assistant" ? "assistant" : "user", ["content"] = content });
        }
        var body = new JsonObject { ["model"] = request.Model, ["max_tokens"] = request.MaxTokens, ["stream"] = true, ["messages"] = messages };
        if (system.Length > 0) body["system"] = system.ToString();
        if (request.OfferReadFile) body["tools"] = new JsonArray(new JsonObject { ["name"] = "read_file", ["description"] = "Read one of the files supplied with this handoff, by name.", ["input_schema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["name"] = new JsonObject { ["type"] = "string" } }, ["required"] = new JsonArray("name") } });
        using var http = ModelHttp.Client(Timeout.InfiniteTimeSpan);
        using var msg = Request(HttpMethod.Post, "/messages", body);
        HttpResponseMessage r;
        try { r = await http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (HttpRequestException e) { throw ModelHttp.Unreachable(e); }
        using (r)
        {
            if (!r.IsSuccessStatusCode) throw ModelHttp.Status(r, await r.Content.ReadAsStringAsync(ct));
            var text = new StringBuilder(); var calls = new Dictionary<int, (string Id, string Name, StringBuilder Args)>();
            string? model = null; int? inTok = null, outTok = null; bool finished = false;
            try
            {
                using var reader = new StreamReader(await r.Content.ReadAsStreamAsync(ct));
                string? name = null; var data = new StringBuilder();
                while (await reader.ReadLineAsync(ct) is { } line)
                {
                    if (line.StartsWith("event:")) { name = line[6..].Trim(); continue; }
                    if (line.StartsWith("data:")) { data.Append(line[5..].TrimStart()); continue; }
                    if (line.Length != 0 || data.Length == 0) continue;
                    var e = JsonNode.Parse(data.ToString()); data.Clear();
                    switch (name ?? e?["type"]?.GetValue<string>())
                    {
                        case "message_start": model = e?["message"]?["model"]?.GetValue<string>(); inTok = e?["message"]?["usage"]?["input_tokens"]?.GetValue<int>(); outTok = e?["message"]?["usage"]?["output_tokens"]?.GetValue<int>(); break;
                        case "content_block_start" when (e?["content_block"]?["type"]?.GetValue<string>() == "tool_use"):
                            { int i = e["index"]?.GetValue<int>() ?? 0; calls[i] = (e["content_block"]?["id"]?.GetValue<string>() ?? "call" + i, e["content_block"]?["name"]?.GetValue<string>() ?? "", new StringBuilder()); break; }
                        case "content_block_delta":
                            {
                                var d = e?["delta"];
                                if (d?["type"]?.GetValue<string>() == "text_delta" && d["text"]?.GetValue<string>() is { Length: > 0 } piece) { text.Append(piece); onToken(piece); }
                                else if (d?["type"]?.GetValue<string>() == "input_json_delta" && calls.TryGetValue(e?["index"]?.GetValue<int>() ?? 0, out var c)) c.Args.Append(d["partial_json"]?.GetValue<string>() ?? "");
                                break;
                            }
                        case "message_delta": if (e?["usage"]?["output_tokens"] is { } ot) outTok = ot.GetValue<int>(); break;
                        case "message_stop": finished = true; break;
                        case "error":
                            throw new ModelException(text.Length == 0 ? "provider_error" : "dropped", "The provider stopped this response: " + ModelHttp.Shorten(e?["error"]?["message"]?.GetValue<string>() ?? "unknown error"), false, null, text.ToString());
                    }
                    name = null;
                }
            }
            catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
            catch (Exception ex) when (ex is IOException or HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            { throw new ModelException(text.Length == 0 ? "provider_error" : "dropped", "The stream dropped" + (text.Length == 0 ? " before any output." : " after output began."), false, null, text.ToString()); }
            catch (JsonException) { throw new ModelException("protocol", "The provider sent an unreadable stream.", false, null, text.ToString()); }
            if (!finished) throw new ModelException(text.Length == 0 ? "provider_error" : "dropped", text.Length == 0 ? "The stream ended before any output." : "The stream dropped after output began.", false, null, text.ToString());
            return new(text.ToString(), [.. calls.OrderBy(c => c.Key).Select(c => new ToolCall(c.Value.Id, c.Value.Name, c.Value.Args.ToString()))], model, null, inTok, outTok, null);
        }
    }
}
