using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LocalMind.AgentHub.Core;

// --- AH93 · recovery messages ---------------------------------------------------------------------------------------------------
/// <summary>
/// Every recovery message says what happened, what was saved and one action that works. None of them blames the network unless the failure itself was a connection failure.
/// </summary>
public static class Recovery
{
    public static string MissingKey(string? connection = null) =>
        $"No key is stored for {(connection == null ? "this connection" : $"“{connection}”")}, so nothing was sent to it. Your task and its draft are saved. Open Connections, choose Enter key, then send again; or give the role a local model in Team, which needs no key.";

    public static string WorkerStartup(string? detail = null) =>
        $"The background worker did not start{(string.IsNullOrWhiteSpace(detail) ? "" : " (" + detail.Trim().TrimEnd('.') + ")")}. Your workspace files were not opened or changed, so nothing was lost. Restart Agent Hub. If it happens again, check that LocalMind.AgentHub.Worker.dll is in the same folder as the app, or reinstall it.";

    public static string WorkerStopped() =>
        "The background worker stopped while handling that request. Everything saved before it is intact; the request that was running may not have been recorded. Restart Agent Hub, then open the task and look at its latest state before trying again.";

    public static string BudgetExhausted(double estimate, double left, string currency) =>
        $"This run was not sent: its estimate ({estimate:0.0000} {currency}) is more than the {left:0.0000} {currency} left in this project's budget. The task and its draft are saved and nothing was spent. Raise the budget in Team, or give the role a local model, then send again.";

    public static string ToolDenied(string? file) =>
        $"The model asked to read “{file}”, which was not part of this handoff, so it was told no and the file never left this computer. The run goes on without it. To let a model see that file, add it to the handoff and send again.";

    /// <summary>The internet is blamed only when the exception is an actual connection failure (nothing answered); an answer such as 401 or 500 is reported as that answer.</summary>
    public static string Unreachable(string service, Exception cause, string endpoint)
    {
        bool connection = cause is HttpRequestException { StatusCode: null } or SocketException || cause.InnerException is SocketException;
        return connection
            ? $"Nothing answered at {endpoint} ({cause.GetBaseException().Message.TrimEnd('.')}). {service} may not be running, or the address may be wrong. Your task is saved. Start {service} or correct the address in Connections, then probe again."
            : $"{service} at {endpoint} answered, but not in a way Agent Hub can use ({cause.Message.TrimEnd('.')}). Your task is saved. Check the endpoint in Connections, then probe again.";
    }
}

// --- AH92 · vocabulary -----------------------------------------------------------------------------------------------------------
public sealed record Term(string Key, string Label, string Means, string Evidence, string Example);

/// <summary>The words the window uses for the state of work. Each has one meaning, one kind of evidence and one plain example; the two never overlap.</summary>
public static class Vocabulary
{
    public static readonly IReadOnlyList<Term> Terms =
    [
        new("waiting", "Waiting", "Work that is ready but has not started, because it is queued or paused.", "An attempt is queued for a free project slot, or paused by you. The task has no unfinished prerequisite.", "“Release notes” is Waiting for a free project slot while two other attempts run."),
        new("blocked", "Blocked", "A task that cannot start because a prerequisite task is not finished.", "The task has a prerequisite whose status is not Done. The window names it.", "“QA” is Blocked by “Release notes” until that is Done."),
        new("offline", "Offline", "A model connection that did not answer its last probe.", "The connection's last probe failed. Nothing is wrong with the task itself.", "“Ollama on this computer” is Offline because nothing answered at its address."),
        new("partial", "Partial", "An attempt that stopped before it finished, with the text it had produced kept.", "The attempt ended interrupted or failed and its partial text is stored.", "The builder's attempt is Partial: the computer slept after 40 words."),
        new("rejected", "Changes requested", "You looked at a revision and asked for it to change. It is not accepted and the task stays open.", "A decision of changes requested exists for that revision.", "You asked for changes to revision 2 of “Release notes”: add the missing item."),
        new("accepted", "Accepted", "You accepted this exact revision. Only you can do this; a reviewer's approval is a recommendation.", "A decision of accepted exists for that revision.", "You accepted revision 3 of “Release notes”."),
    ];

    public static Term Of(string key) => Terms.First(t => t.Key == key);
}

// --- AH94 · agent updates --------------------------------------------------------------------------------------------------------
/// <summary>Updates are built only from fields that exist: who, what, which revision, for whom. Nothing is invented and nothing is cheerful.</summary>
public static class Updates
{
    public static readonly string[] Banned = ["great news", "excited", "thrilled", "happy to", "successfully", "let me know", "i hope", "as an ai", "delighted", "amazing"];

    public static string Draft(string role, int revision, string title, bool reviewRequired, string excerpt) =>
        $"The {role} submitted revision {revision} of “{title}” to {(reviewRequired ? "the reviewer, then to you" : "you")}. It is a draft; nothing is accepted until you decide." + (excerpt.Length > 0 ? " " + excerpt : "");

    public static string Attempt(string role, string model, string status, string title, string reason, int? partialChars)
    {
        string s = status.Replace('_', ' ');
        string r = reason.Trim().TrimEnd('.');
        if (status == "finished") return $"The {role} ({model}) finished its attempt for “{title}”.";
        string tail = partialChars is > 0 ? $" {partialChars} characters of its text are kept." : "";
        return $"The {role} ({model}) {(status == "failed" ? "failed on" : "stopped on")} “{title}” ({s}){(r.Length == 0 || r == "Finished" ? "" : ": " + r)}.{tail}";
    }

    public static bool Clean(string text) => !Banned.Any(b => text.Contains(b, StringComparison.OrdinalIgnoreCase));
}

// --- AH58 · team recipes ---------------------------------------------------------------------------------------------------------
public sealed record RecipeRole(string Role, string Provider, string Model, bool NeedsTools, bool NeedsVision);
public sealed record Recipe(int Version, string Name, IReadOnlyList<RecipeRole> Roles, int MaxSteps, int MaxSeconds, int MaxToolCalls, int MaxOutputTokens, bool AutoReview, int MaxConcurrency);
public sealed record RecipeMatch(string Role, string? ConnectionId, string Model, string Note);
public sealed record RecipePreview(Recipe? Recipe, IReadOnlyList<string> Problems, IReadOnlyList<string> Dropped, IReadOnlyList<RecipeMatch> Matches);

/// <summary>
/// A recipe is roles, model names, what each role needs, and limits. It never holds an endpoint, key, consent, price or file grant: those belong to the person who owns them.
/// Import reads the text, reports what is wrong and what it dropped, and proposes matches against the connections this workspace already has; applying them is a separate step.
/// </summary>
public static class Recipes
{
    public const int Version = 1;
    private static readonly string[] Allowed = ["version", "name", "roles", "role", "provider", "model", "needsTools", "needsVision", "maxSteps", "maxSeconds", "maxToolCalls", "maxOutputTokens", "autoReview", "maxConcurrency"];
    private static readonly string[] Forbidden = ["key", "credential", "secret", "token", "password", "consent", "grant", "endpoint", "price", "files", "budget", "authorization"];
    private static readonly JsonSerializerOptions Indented = new(Protocol.Json) { WriteIndented = true };

    public static string Export(string name, TeamView team)
    {
        var roles = team.Assignments.Select(a =>
        {
            var c = team.Connections.FirstOrDefault(x => x.Id == a.ConnectionId);
            var caps = c?.Models.FirstOrDefault(m => m.Id == a.ModelId)?.Capabilities;
            return new RecipeRole(a.Role, c?.Provider ?? "ollama", a.ModelId, caps?.Tools == true, caps?.Vision == true);
        }).ToList();
        var s = team.Settings;
        return JsonSerializer.Serialize(new Recipe(Version, name, roles, s.MaxSteps, s.MaxSeconds, s.MaxToolCalls, s.MaxOutputTokens, s.AutoReview, s.MaxConcurrency), Indented);
    }

    private static bool Flag(JsonObject o, string name) => o.FirstOrDefault(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value?.GetValue<bool?>() == true;

    public static RecipePreview Preview(string text, TeamView team)
    {
        List<string> problems = [], dropped = [];
        JsonNode? root;
        try { root = JsonNode.Parse(text); } catch (JsonException) { return new(null, ["The recipe is not valid JSON. Paste the whole recipe text."], [], []); }
        if (root is not JsonObject o) return new(null, ["The recipe must be one JSON object."], [], []);
        foreach (var k in o.Select(p => p.Key).Concat(o["roles"]?.AsArray().OfType<JsonObject>().SelectMany(r => r.Select(p => p.Key)) ?? []))
        {
            if (Allowed.Contains(k, StringComparer.OrdinalIgnoreCase)) continue;
            dropped.Add(Forbidden.Any(f => k.Contains(f, StringComparison.OrdinalIgnoreCase)) ? $"“{k}” was removed: keys, grants, prices, endpoints and file permissions never travel with a recipe." : $"“{k}” was removed: it is not part of a recipe.");
        }
        int version = o["version"]?.GetValue<int?>() ?? 0;
        if (version != Version) problems.Add(version == 0 ? "The recipe has no version." : $"This recipe is version {version}; this build reads version {Version}.");
        var roles = new List<RecipeRole>();
        foreach (var r in o["roles"]?.AsArray().OfType<JsonObject>() ?? [])
        {
            string role = r["role"]?.GetValue<string>() ?? "", provider = r["provider"]?.GetValue<string>() ?? "", model = r["model"]?.GetValue<string>() ?? "";
            if (!Team.Roles.Contains(role)) { problems.Add($"“{role}” is not a role here. Roles are {string.Join(", ", Team.Roles)}."); continue; }
            if (provider is not ("ollama" or "openrouter")) { problems.Add($"The {role} names the provider “{provider}”, which is not supported."); continue; }
            if (string.IsNullOrWhiteSpace(model)) { problems.Add($"The {role} has no model name."); continue; }
            roles.Add(new(role, provider, model, Flag(r, "needsTools"), Flag(r, "needsVision")));
        }
        if (roles.Count == 0 && problems.Count == 0) problems.Add("The recipe lists no roles.");
        if (roles.GroupBy(r => r.Role).Any(g => g.Count() > 1)) problems.Add("A role appears more than once.");
        int Num(string k, int d, int lo, int hi) { int v = o[k]?.GetValue<int?>() ?? d; if (v < lo || v > hi) { problems.Add($"{k} must be {lo}–{hi}."); return d; } return v; }
        var recipe = new Recipe(version, o["name"]?.GetValue<string>() ?? "Imported recipe", roles, Num("maxSteps", 8, 1, 50), Num("maxSeconds", 120, 5, 3600), Num("maxToolCalls", 8, 0, 50), Num("maxOutputTokens", 2048, 16, 32768), o["autoReview"]?.GetValue<bool?>() ?? true, Num("maxConcurrency", 2, 1, 8));
        var matches = new List<RecipeMatch>();
        foreach (var r in roles)
        {
            var hit = team.Connections.Where(c => c.Provider == r.Provider).Select(c => (c, m: c.Models.FirstOrDefault(m => m.Id == r.Model))).FirstOrDefault(x => x.m != null);
            if (hit.m == null) matches.Add(new(r.Role, null, r.Model, $"No connection here offers {r.Model} on {r.Provider}. Add that connection in Connections, then preview again."));
            else if (r.NeedsTools && hit.m.Capabilities.Tools != true) matches.Add(new(r.Role, null, r.Model, $"{r.Model} is offered but does not report tool support, which this recipe needs for the {r.Role}."));
            else if (r.NeedsVision && hit.m.Capabilities.Vision != true) matches.Add(new(r.Role, null, r.Model, $"{r.Model} is offered but does not report image support, which this recipe needs for the {r.Role}."));
            else matches.Add(new(r.Role, hit.c.Id, r.Model, $"Matches “{hit.c.Label}”."));
        }
        return new(recipe, problems, dropped, matches);
    }
}

// --- AH117 · feedback ------------------------------------------------------------------------------------------------------------
public sealed record FeedbackReport(string BuildVersion, string Os, string? RunId, string Message, bool ConsentToShare, string? ConsentAt, string CreatedAt, string Diagnostics);

/// <summary>A report is written to a file the tester can read before anyone else sees it. It carries the build, the run it is about and the tester's consent; project text is never added.</summary>
public static class Feedback
{
    public static FeedbackReport Build(string version, string? runId, string message, bool consent, string diagnostics, DateTime now) =>
        new(version, System.Runtime.InteropServices.RuntimeInformation.OSDescription, string.IsNullOrWhiteSpace(runId) ? null : runId, message.Trim(), consent, consent ? now.ToString("O") : null, now.ToString("O"), consent ? diagnostics : "(not included: consent to share diagnostics was not given)");

    public static string Render(FeedbackReport r) => JsonSerializer.Serialize(r, new JsonSerializerOptions(Protocol.Json) { WriteIndented = true });
}

// --- AH53 · the built-in tutorial responder ---------------------------------------------------------------------------------------
/// <summary>
/// A tiny local endpoint shaped like Ollama that writes a fixed, honest tutorial reply. It is not a model and it says so. It exists only while the owner has chosen the offline tutorial.
/// </summary>
public sealed class TutorialResponder : IDisposable
{
    public const string ModelId = "tutorial-writer";
    public const string Label = "Tutorial responder (built in, offline, not an AI model)";
    private readonly TcpListener listener;
    private readonly CancellationTokenSource stop = new();
    public int Port { get; }
    public string Url => $"http://localhost:{Port}";
    /// <summary>Delay between streamed chunks, so a measurement can keep a stream open.</summary>
    public int ChunkDelayMs { get; set; }
    /// <summary>How many chunks a reply has (default is a short reply).</summary>
    public int Chunks { get; set; } = 6;
    public int Requests { get; private set; }

    public TutorialResponder(int preferredPort = 0)
    {
        try { listener = new(IPAddress.Loopback, preferredPort); listener.Start(); }
        catch (SocketException) { listener = new(IPAddress.Loopback, 0); listener.Start(); }
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Loop();
    }

    private async Task Loop()
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await listener.AcceptTcpClientAsync(stop.Token); } catch { return; }
            _ = Serve(c);
        }
    }

    private async Task Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                var s = client.GetStream(); var head = new StringBuilder(); var one = new byte[1];
                while (!head.ToString().EndsWith("\r\n\r\n")) { if (await s.ReadAsync(one) == 0) return; head.Append((char)one[0]); }
                var lines = head.ToString().Split("\r\n"); var first = lines[0].Split(' ');
                int len = 0; foreach (var l in lines.Skip(1)) if (l.StartsWith("content-length:", StringComparison.OrdinalIgnoreCase)) len = int.Parse(l[(l.IndexOf(':') + 1)..].Trim());
                var body = new byte[len]; int read = 0; while (read < len) { int n = await s.ReadAsync(body.AsMemory(read)); if (n == 0) break; read += n; }
                Requests++;
                string path = first[1];
                async Task Send(int status, string type, string text, bool close = true) => await s.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 {status} OK\r\nContent-Type: {type}\r\n{(close ? $"Content-Length: {Encoding.UTF8.GetByteCount(text)}\r\n" : "")}Connection: close\r\n\r\n{text}"));
                if (path == "/api/tags") { await Send(200, "application/json", new JsonObject { ["models"] = new JsonArray(new JsonObject { ["name"] = ModelId, ["model"] = ModelId }) }.ToJsonString()); return; }
                if (path == "/api/show") { await Send(200, "application/json", "{\"capabilities\":[\"completion\"]}"); return; }
                if (path != "/api/chat") { await Send(404, "application/json", "{}"); return; }
                string packet = "";
                try { packet = JsonNode.Parse(Encoding.UTF8.GetString(body, 0, read))?["messages"]?.AsArray().LastOrDefault(m => m?["role"]?.GetValue<string>() == "user")?["content"]?.GetValue<string>() ?? ""; } catch (JsonException) { }
                var plines = packet.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                string ask = plines.FirstOrDefault(l => l.StartsWith("Criteria:") || l.StartsWith("Goal:")) is { } g ? g[(g.IndexOf(':') + 1)..].Trim() : plines.FirstOrDefault(l => l.Length > 3) ?? "your task";
                if (ask.Length > 120) ask = ask[..120] + "…";
                string[] parts = ["Tutorial draft. ", "This text came from the built-in tutorial responder, ", "which is not an AI model: ", "it only echoes what it was given. ", $"It received: “{ask}”. ", "A real model would write the work here; you would read it, then accept it or ask for changes."];
                await s.WriteAsync(Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/x-ndjson\r\nConnection: close\r\n\r\n"));
                foreach (var p in parts.Take(Math.Max(1, Chunks)).Concat(Enumerable.Range(0, Math.Max(0, Chunks - parts.Length)).Select(i => $"More tutorial text {i + 1}. ")))
                {
                    if (ChunkDelayMs > 0) await Task.Delay(ChunkDelayMs, stop.Token);
                    await s.WriteAsync(Encoding.UTF8.GetBytes(new JsonObject { ["model"] = ModelId, ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = p }, ["done"] = false }.ToJsonString() + "\n"));
                    await s.FlushAsync();
                }
                await s.WriteAsync(Encoding.UTF8.GetBytes(new JsonObject { ["model"] = ModelId, ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = "" }, ["done"] = true, ["prompt_eval_count"] = 0, ["eval_count"] = 0 }.ToJsonString() + "\n"));
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        }
    }

    public void Dispose() { stop.Cancel(); listener.Stop(); }
}
