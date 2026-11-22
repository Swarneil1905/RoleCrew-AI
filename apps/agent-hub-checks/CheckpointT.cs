using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using LocalMind.AgentHub;
using LocalMind.AgentHub.Core;

/// <summary>Day 9 · provider contracts against synthetic responses (AH17, AH18) and the Day 8 corrections that need no window.</summary>
internal static class CheckpointT
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Console.WriteLine($"PASS {message}");
    }

    /// <summary>A loopback server whose replies are written by the test. It records the last request so headers and body can be checked.</summary>
    private sealed class Scripted : IDisposable
    {
        private readonly HttpListener l = new();
        public string Url { get; }
        public Dictionary<string, string> Headers { get; private set; } = [];
        public string Body { get; private set; } = "";
        public string Path { get; private set; } = "";
        public Func<HttpListenerContext, Task> Handler { get; set; } = _ => Task.CompletedTask;
        public Scripted()
        {
            int port; using (var t = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0)) { t.Start(); port = ((IPEndPoint)t.LocalEndpoint).Port; }
            Url = $"http://127.0.0.1:{port}"; l.Prefixes.Add(Url + "/"); l.Start(); _ = Loop();
        }
        private async Task Loop()
        {
            while (l.IsListening)
            {
                HttpListenerContext c; try { c = await l.GetContextAsync(); } catch { return; }
                Headers = c.Request.Headers.AllKeys.Where(k => k != null).ToDictionary(k => k!, k => c.Request.Headers[k]!, StringComparer.OrdinalIgnoreCase);
                Path = c.Request.Url!.AbsolutePath; Body = new StreamReader(c.Request.InputStream).ReadToEnd();
                _ = Task.Run(async () => { try { await Handler(c); } catch { } finally { try { c.Response.Close(); } catch { } } });
            }
        }
        public void Dispose() { try { l.Stop(); l.Close(); } catch { } }
    }

    private static async Task Write(HttpListenerContext c, int status, string contentType, string body)
    {
        c.Response.StatusCode = status; c.Response.ContentType = contentType;
        var b = Encoding.UTF8.GetBytes(body); await c.Response.OutputStream.WriteAsync(b);
    }
    private static Task Json(HttpListenerContext c, int status, string body) => Write(c, status, "application/json", body);
    private static Task Sse(HttpListenerContext c, string body) => Write(c, 200, "text/event-stream", body);

    private static readonly ChatRequest Ask = new("m1", [new("system", "Be brief."), new("user", "hello")], 64, false, null);

    private static async Task<ModelException> Fails(Func<Task> f) { try { await f(); } catch (ModelException e) { return e; } throw new InvalidOperationException("expected a ModelException"); }

    public static async Task Run(string dir)
    {
        Directory.CreateDirectory(dir);
        Profiles();
        await OpenAiShape();
        await AnthropicShape();
        await Failures();
        await Cancellation();
        Regional();
        Charts();
        ConnectionKinds();
        await FeedbackSaves(Path.Combine(dir, "feedback"));
        await Window(Path.Combine(dir, "window"));
    }

    /// <summary>Makes a workspace whose builder (a scripted local model, not an AI) has delivered one revision holding a chart block, so the running app can open it. Not part of the suite.</summary>
    public static async Task SeedChart(string dir)
    {
        Directory.CreateDirectory(dir);
        await using var b = await CheckpointI.NewBench(dir);
        const string F = "```";
        string Reply(string kind, string points) => "Result.\n" + F + "chart\n{\"type\":\"" + kind + "\",\"title\":\"Weekly " + kind + "\",\"unit\":\"tasks\",\"points\":[" + points + "]}\n" + F + "\nDone.";
        const string Mixed = "{\"label\":\"Mon\",\"value\":3},{\"label\":\"Tue\",\"value\":-1.5},{\"label\":\"Wed\",\"value\":5},{\"label\":\"Thu\",\"value\":-4},{\"label\":\"Fri\",\"value\":1.5}";
        string reply = Reply("bar", Mixed);
        await CheckpointI.LocalTeam(b, answer: r => CheckpointI.Text(r, reply));
        // Each card needs one chart output. Background reviews otherwise compete with the next builder for a slot.
        await b.W.SetProjectSettingsAsync(b.Db, CheckpointJ.C(), b.Settings with { AutoReview = false });
        foreach (var (title, text) in new[] { ("Mixed bars", Reply("bar", Mixed)), ("Mixed line", Reply("line", Mixed)), ("Bad point", Reply("bar", "{\"label\":\"a\",\"value\":1},7,[1,2]")) })
        {
            reply = text;
            string task = b.Task(title, "A chart of the week.");
            var a = await b.Settled((await b.W.DispatchAsync(b.Db, CheckpointJ.C(), task, "builder")).Id);
            Console.WriteLine("seeded " + b.Db + " task " + title + " " + task + " attempt state " + a.Active);
        }
    }

    // AH17/AH18 profiles
    private static void Profiles()
    {
        string[] ids = ["ollama", "openrouter", "openai", "anthropic", "gemini", "deepseek", "kimi"];
        Check(ids.All(Providers.Known) && !Providers.Known("copilot"), "the seven providers are known and an unknown name is not");
        var kimi = Providers.Of("kimi")!;
        Check(kimi.Note.Contains("not Kimi Code") && kimi.Company.Contains("Moonshot") && kimi.AltEndpoint == "https://api.moonshot.cn/v1" && kimi.Endpoint == "https://api.moonshot.ai/v1", "Kimi is identified as ordinary Moonshot API calls, not Kimi Code, with both regional endpoints");
        Check(Providers.Of("anthropic")!.Family == "anthropic" && new[] { "openai", "gemini", "deepseek", "kimi", "openrouter" }.All(i => Providers.Of(i)!.Family == "openai"), "Anthropic speaks its own wire format and the others speak the OpenAI-compatible one");
        Check(Providers.Of("gemini")!.Endpoint.Contains("generativelanguage.googleapis.com") && Providers.Of("deepseek")!.Endpoint == "https://api.deepseek.com", "Gemini and DeepSeek default to their documented endpoints");
        Check(Providers.All.Where(p => p.Id != "ollama").All(p => p.Endpoint.StartsWith("https://") && p.Cloud), "every provider but Ollama is a cloud provider reached over https");
    }

    // OpenAI-compatible: OpenAI, Gemini, DeepSeek, Kimi
    private static async Task OpenAiShape()
    {
        foreach (var provider in new[] { "openai", "gemini", "deepseek", "kimi" })
        {
            using var s = new Scripted();
            s.Handler = c => c.Request.HttpMethod == "GET"
                ? Json(c, 200, """{"data":[{"id":"m1","supports_image_in":true,"supports_tools":false},{"id":"m2"}]}""")
                : Sse(c, "data: {\"model\":\"m1\",\"choices\":[{\"delta\":{\"content\":\"Hel\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"lo\"}}]}\n\ndata: {\"choices\":[],\"usage\":{\"prompt_tokens\":11,\"completion_tokens\":2}}\n\ndata: [DONE]\n\n");
            var client = new GatewayClient(s.Url, () => "sk-test", provider);
            var models = await client.ListModelsAsync(CancellationToken.None);
            Check(s.Headers["Authorization"] == "Bearer sk-test" && models.Count == 2, $"{provider}: the key goes as a bearer token and the listing is read");
            Check(models[0].Capabilities.Vision == true && models[0].Capabilities.Tools == false && models[1].Capabilities.Vision == null && models[1].Capabilities.Tools == null, $"{provider}: only the capabilities the listing reports are recorded; silence stays unknown");
            var tokens = new List<string>();
            var r = await client.ChatAsync(Ask, tokens.Add, CancellationToken.None);
            Check(r.Text == "Hello" && string.Join("|", tokens) == "Hel|lo" && r.InputTokens == 11 && r.OutputTokens == 2 && r.ReportedProvider == null, $"{provider}: streamed text arrives in order with reported usage and no invented routing");
            Check(JsonNode.Parse(s.Body)!["stream_options"]?["include_usage"]?.GetValue<bool>() == true && client.Provider == provider, $"{provider}: the request asks for usage and the client names its own provider");
        }
        using var g = new Scripted();
        g.Handler = c => Sse(c, "data: {\"provider\":\"Acme\",\"choices\":[{\"delta\":{\"content\":\"x\"}}]}\n\ndata: [DONE]\n\n");
        var or = await new GatewayClient(g.Url, () => "k").ChatAsync(Ask, _ => { }, CancellationToken.None);
        Check(or.ReportedProvider == "Acme" && JsonNode.Parse(g.Body)!["stream_options"] == null, "OpenRouter keeps its routed-provider report and is unchanged");
    }

    // Anthropic Messages API
    private static async Task AnthropicShape()
    {
        using var s = new Scripted();
        s.Handler = c => c.Request.HttpMethod == "GET"
            ? Json(c, 200, """{"data":[{"id":"claude-a","capabilities":{"image_input":{"supported":true}}},{"id":"claude-b"}]}""")
            : Sse(c, string.Join("", new[]
            {
                "event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"model\":\"claude-a\",\"usage\":{\"input_tokens\":21,\"output_tokens\":1}}}\n\n",
                "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}\n\n",
                "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"Hi \"}}\n\n",
                "event: ping\ndata: {\"type\":\"ping\"}\n\n",
                "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"there\"}}\n\n",
                "event: message_delta\ndata: {\"type\":\"message_delta\",\"usage\":{\"output_tokens\":7}}\n\n",
                "event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n",
            }));
        var client = new AnthropicClient(s.Url, () => "ak-test");
        var models = await client.ListModelsAsync(CancellationToken.None);
        Check(s.Headers["x-api-key"] == "ak-test" && s.Headers["anthropic-version"] == AnthropicClient.Version && !s.Headers.ContainsKey("Authorization"), "Anthropic: key and version go in their own headers, not as a bearer token");
        Check(models.Count == 2 && models[0].Capabilities.Vision == true && models[1].Capabilities.Vision == null, "Anthropic: the listing's reported image support is kept and silence stays unknown");
        var tokens = new List<string>();
        var r = await client.ChatAsync(Ask, tokens.Add, CancellationToken.None);
        var body = JsonNode.Parse(s.Body)!;
        Check(r.Text == "Hi there" && string.Join("|", tokens) == "Hi |there" && r.InputTokens == 21 && r.OutputTokens == 7 && r.ReportedModel == "claude-a", "Anthropic: streamed text, final usage and reported model are read from the events");
        Check(body["system"]?.GetValue<string>() == "Be brief." && body["stream"]!.GetValue<bool>() && body["max_tokens"]!.GetValue<int>() == 64 && s.Path == "/messages", "Anthropic: the system prompt is a top-level field and the request streams to /messages");

        s.Handler = c => Sse(c, "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"tool_use\",\"id\":\"t1\",\"name\":\"read_file\"}}\n\nevent: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"{\\\"name\\\":\"}}\n\nevent: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"\\\"a.txt\\\"}\"}}\n\nevent: message_stop\ndata: {\"type\":\"message_stop\"}\n\n");
        var tool = await client.ChatAsync(Ask with { OfferReadFile = true }, _ => { }, CancellationToken.None);
        Check(tool.ToolCalls is [{ Id: "t1", Name: "read_file", Arguments: "{\"name\":\"a.txt\"}" }], "Anthropic: a streamed tool call is reassembled");
    }

    // Errors, normalised the same way for every provider
    private static async Task Failures()
    {
        using var s = new Scripted();
        var clients = new (string Name, IModelClient C)[] { ("openai", new GatewayClient(s.Url, () => "k", "openai")), ("anthropic", new AnthropicClient(s.Url, () => "k")) };
        foreach (var (name, c) in clients)
        {
            foreach (var (status, code, before) in new[] { (401, "auth", true), (429, "throttled", true), (500, "provider_error", false), (529, "provider_error", true) })
            {
                s.Handler = ctx => { if (status == 429) ctx.Response.Headers["Retry-After"] = "3"; return Json(ctx, status, """{"error":{"message":"synthetic failure text"}}"""); };
                var e = await Fails(() => c.ChatAsync(Ask, _ => { }, CancellationToken.None));
                Check(e.Code == code && e.BeforeGeneration == before && (status != 429 || e.RetryAfter == TimeSpan.FromSeconds(3)) && (status < 500 || e.Message.Contains("synthetic failure text")), $"{name}: HTTP {status} becomes {code} with the provider's own sentence kept");
            }
            var none = await Fails(() => (name == "openai" ? new GatewayClient(s.Url, () => null, "openai") : (IModelClient)new AnthropicClient(s.Url, () => null)).ListModelsAsync(CancellationToken.None));
            Check(none.Code == "auth" && none.Message == Recovery.MissingKey() && none.BeforeGeneration, $"{name}: a missing key is refused before anything is sent");
            var gone = await Fails(() => (name == "openai" ? new GatewayClient("http://127.0.0.1:1", () => "k", "openai") : (IModelClient)new AnthropicClient("http://127.0.0.1:1", () => "k")).ListModelsAsync(CancellationToken.None));
            Check(gone.Code == "endpoint_unavailable" && gone.Message.StartsWith("Nothing answered"), $"{name}: an unreachable endpoint is reported as such");
        }
        // A stream that ends or fails after output keeps what arrived and says so.
        s.Handler = c => Sse(c, "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"partial\"}}\n\n");
        var dropped = await Fails(() => clients[1].C.ChatAsync(Ask, _ => { }, CancellationToken.None));
        Check(dropped.Code == "dropped" && dropped.Partial == "partial" && !dropped.BeforeGeneration, "anthropic: a stream that ends early keeps the partial text and is marked dropped");
        s.Handler = c => Sse(c, "data: {\"choices\":[{\"delta\":{\"content\":\"part\"}}]}\n\n");
        var dropped2 = await Fails(() => clients[0].C.ChatAsync(Ask, _ => { }, CancellationToken.None));
        Check(dropped2.Code == "dropped" && dropped2.Partial == "part", "openai: a stream that ends without [DONE] keeps the partial text and is marked dropped");
        s.Handler = c => Sse(c, "event: error\ndata: {\"type\":\"error\",\"error\":{\"type\":\"overloaded_error\",\"message\":\"mid-stream trouble\"}}\n\n");
        var mid = await Fails(() => clients[1].C.ChatAsync(Ask, _ => { }, CancellationToken.None));
        Check(mid.Message.Contains("mid-stream trouble"), "anthropic: an error event inside the stream is reported with the provider's sentence");
    }

    private static async Task Cancellation()
    {
        foreach (var kind in new[] { "openai", "anthropic" })
        {
            using var s = new Scripted();
            s.Handler = async c =>
            {
                c.Response.StatusCode = 200; c.Response.ContentType = "text/event-stream";
                string first = kind == "openai" ? "data: {\"choices\":[{\"delta\":{\"content\":\"one\"}}]}\n\n" : "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"one\"}}\n\n";
                await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(first)); await c.Response.OutputStream.FlushAsync();
                await Task.Delay(20000);
            };
            IModelClient client = kind == "openai" ? new GatewayClient(s.Url, () => "k", "openai") : new AnthropicClient(s.Url, () => "k");
            using var cts = new CancellationTokenSource(); var got = "";
            var run = client.ChatAsync(Ask, t => { got += t; cts.Cancel(); }, cts.Token);
            bool cancelled = false; try { await run.WaitAsync(TimeSpan.FromSeconds(10)); } catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && got == "one", $"{kind}: cancelling mid-stream stops the call promptly as a cancellation, not as a provider failure");
        }
    }

    // AH18: a requested regional model that is not offered
    private static void Regional()
    {
        string m = Team.Unlisted("kimi-k2-turbo", "kimi", "https://api.moonshot.ai/v1", ["moonshot-v1-8k", "moonshot-v1-32k"]);
        Check(m.Contains("kimi-k2-turbo is not offered at https://api.moonshot.ai/v1") && m.Contains("moonshot-v1-8k") && m.Contains("https://api.moonshot.cn/v1") && m.Contains("differ by region"), "an unavailable Kimi model names the endpoint, what it does list and the other regional endpoint");
        string o = Team.Unlisted("gpt-9", "openai", "https://api.openai.com/v1", []);
        Check(o.Contains("has not listed any models yet") && !o.Contains("differ by region"), "a provider with one endpoint gets no regional advice, and a never-probed connection says so");
    }

    // Day 8 follow-up: three different failures read three different ways
    private static void ConnectionKinds()
    {
        ConnectionRow Row(string? error, bool ok = false) => new(new("c1", "openai", "https://api.openai.com/v1", "Work", true, "stored", null, "2026-11-21T10:00:00Z", ok, error, []));
        string S = "\u001f";
        var none = Row("auth" + S + Recovery.MissingKey()); var refused = Row("auth" + S + "The provider rejected this key or its permissions."); var down = Row("endpoint_unavailable" + S + "Nothing answered at the model address (refused).");
        var err = Row("provider_error" + S + "The provider failed with HTTP 500."); var old = Row("some older plain message");
        Check(none.FailureKind == "Missing credentials" && refused.FailureKind == "Credentials refused" && down.FailureKind == "Unreachable" && err.FailureKind == "Provider error", "a probe failure is named as missing credentials, refused credentials, an unreachable endpoint or a provider error");
        Check(none.Probe.Contains("Missing credentials: No key is stored") && down.Probe.Contains("Unreachable: Nothing answered") && !down.Probe.Contains(S) && old.FailureKind == "Provider error" && old.Probe.Contains("some older plain message"), "the row text carries the kind and the provider's sentence, never the separator, and an older plain error still reads");
        Check(Row(null, true).FailureKind == "" && none.Where.Contains("OpenAI") && none.Title.EndsWith("OpenAI"), "a healthy connection shows no failure kind, and a direct provider is named by its company");
    }

    // AH55: supported content only, a static export that names its revision
    private static void Charts()
    {
        const string Fence = "```";
        string good = "Here is the result.\n" + Fence + "chart\n{\"type\":\"bar\",\"title\":\"Tasks <done> & open\",\"unit\":\"tasks\",\"points\":[{\"label\":\"Mon\",\"value\":3},{\"label\":\"Tue\",\"value\":-1.5},{\"label\":\"Wed\",\"value\":5}]}\n" + Fence + "\nDone.";
        var ok = Visuals.Parse(good);
        Check(ok.Chart is { Kind: "bar", Points.Count: 3 } && ok.Refusal == null && Visuals.Parse("plain text").Chart == null && Visuals.Parse("plain text").Refusal == null, "a chart block in a revision is read; text with no chart block shows no visual and no complaint");
        string Block(string lang, string body) => Fence + lang + "\n" + body + "\n" + Fence;
        foreach (var (text, reason) in new[]
        {
            (Block("html", "<script>alert(1)</script>"), "html"), (Block("svg", "<svg onload=x/>"), "svg"),
            (Block("chart", "{\"type\":\"pie\",\"points\":[{\"label\":\"a\",\"value\":1}]}"), "not supported"), (Block("chart", "{\"type\":\"bar\",\"points\":[]}"), "no points"),
            (Block("chart", "{nope"), "not valid JSON"), (Block("chart", "{\"type\":\"line\",\"points\":[{\"label\":\"a\",\"value\":\"x\"}]}"), "Point 1"),
        })
        {
            var r = Visuals.Parse(text);
            Check(r.Chart == null && r.Refusal!.Contains(reason), $"unsupported or invalid content ({reason}) is refused with a reason and nothing is drawn");
        }
        Check(Visuals.Parse(Block("chart", "{\"type\":\"bar\",\"points\":[" + string.Join(",", Enumerable.Range(0, 51).Select(i => "{\"label\":\"p" + i + "\",\"value\":" + i + "}")) + "]}")).Refusal!.Contains("at most 50"), "more than 50 points is refused");
        string svg = Visuals.ExportSvg(ok.Chart!, "task-1", "Weekly report", 3, "out-9", good);
        var doc = new System.Xml.XmlDocument(); doc.LoadXml(svg);
        Check(svg.Contains("revision 3") && svg.Contains("out-9") && svg.Contains(Visuals.Fingerprint(good)) && svg.Contains("Weekly report") && svg.Contains("&lt;done&gt;"), "the export names the task, revision, output and a fingerprint of the revision text, and escapes the title");
        Check(!svg.Contains("<script") && !svg.Contains("href") && !svg.Contains("onload") && doc.DocumentElement!.Name == "svg", "the export is well-formed static SVG with no script and no links");
        Check(Visuals.ExportSvg(ok.Chart!, "task-1", "Weekly report", 4, "out-10", good + " ") != svg && Visuals.Fingerprint(good) != Visuals.Fingerprint(good + " "), "another revision exports a different picture with its own identity");
        string line = Visuals.ExportSvg(Visuals.Parse(good.Replace("\"bar\"", "\"line\"")).Chart!, "t", "T", 1, "o", good);
        Check(line.Contains("<polyline") && !line.Contains("<rect x="), "a line chart is drawn as a line");
        // Review corrections: a point that is not an object is refused, not thrown on
        foreach (var bad in new[] { "5", "[1,2]", "null", "\"x\"" })
        {
            var r = Visuals.Parse(Block("chart", "{\"type\":\"bar\",\"points\":[{\"label\":\"a\",\"value\":1}," + bad + "]}"));
            Check(r.Chart == null && r.Refusal!.Contains("Point 2 must be an object"), $"a chart point written as {bad} is refused with a reason instead of an exception");
        }
        // Native rows and the SVG share one axis: signs, direction and trend agree
        var mixed = Visuals.Parse(good).Chart!; var rows = HubViewModel.Rows(mixed);
        double zero = rows[0].ZeroLeft;
        Check(rows[0].BarLeft == zero && rows[0].Bar > 0 && rows[1].BarLeft < zero && Math.Abs(rows[1].BarLeft + rows[1].Bar - zero) < 0.01 && rows[2].BarLeft == zero && rows[2].Bar > rows[0].Bar, "native bars run from the zero line toward their sign: a negative value sits left of zero, positive right, in proportion");
        Check(rows[1].AutomationName.Contains("negative") && rows[1].AutomationName.Contains("down 4.5 from previous") && rows[2].AutomationName.Contains("up 6.5 from previous") && rows[1].AutomationName.Contains("point 2 of 3"), "each point's keyboard name states its sign, change from the previous point and position");
        var lineChart = Visuals.Parse(good.Replace("\"bar\"", "\"line\"")).Chart!; var plot = HubViewModel.Plot(lineChart);
        var svgPts = System.Text.RegularExpressions.Regex.Match(line, "polyline points=\"([^\"]+)\"").Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => double.Parse(t.Split(',')[1], System.Globalization.CultureInfo.InvariantCulture)).ToList();
        double svgTop = 40, svgH = 360 - 40 - 90;
        Check(plot.Count == 3 && svgPts.Count == 3 && Enumerable.Range(0, 3).All(i => Math.Abs((svgPts[i] - svgTop) / svgH - plot[i].Y / HubViewModel.PlotHeight) < 0.01) && plot[1].Y > plot[0].Y && plot[2].Y < plot[1].Y && HubViewModel.Rows(lineChart).All(r => !r.IsBar), "the native line puts every point at the same height fraction as the export: down to the negative, up to the peak, drawn as dots on a line");
    }

    // Day 8 P2: reports saved in the same second keep their own contents
    private static async Task FeedbackSaves(string folder)
    {
        Directory.CreateDirectory(folder);
        var files = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() => HubViewModel.SaveNew(folder, $"{{\"consent\":{(i % 2 == 0 ? "true" : "false")},\"n\":{i}}}"))));
        var texts = files.Select(f => JsonNode.Parse(File.ReadAllText(f))!).ToList();
        Check(files.Distinct().Count() == 20 && texts.Select(t => t["n"]!.GetValue<int>()).Order().SequenceEqual(Enumerable.Range(0, 20)) && texts.All(t => t["consent"]!.GetValue<bool>() == (t["n"]!.GetValue<int>() % 2 == 0)), "twenty reports saved at the same moment are twenty files, each with its own contents and consent choice");
    }

    private static HubViewModel Hub(WorkerClient w, string folder)
    {
        var hub = CheckpointK.NewHub(w, Path.Combine(folder, "layouts"));
        hub.Drafts = new DraftStore(Path.Combine(folder, "drafts"));
        hub.TutorialFolder = Path.Combine(folder, "tutorial");
        hub.BetaFolder = Path.Combine(folder, "feedback");
        return hub;
    }

    // Day 8 P1 (recipe Apply binding) and AH56 (voice) through the view model, on the offline tutorial workspace
    private static async Task Window(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        var hub = Hub(b.W, folder);
        await hub.StartTutorialCommand.RunAsync();
        await CheckpointJ.Until(() => hub.CanWrite && hub.Tasks.Count == 1, 30000, "tutorial open");
        hub.SelectedTask = hub.Tasks[0];
        string db = Path.Combine(folder, "tutorial", ProjectStore.FileName);

        await hub.MakeRecipeCommand.RunAsync();
        await hub.PreviewRecipeCommand.RunAsync();
        Check(hub.ApplyRecipeCommand.CanExecute(null), "a recipe made from this team and previewed can be applied");
        string good = hub.RecipeText;
        hub.RecipeText = "{}";
        Check(!hub.ApplyRecipeCommand.CanExecute(null) && hub.RecipePreviewText.Contains("Preview the recipe again"), "editing the recipe text after the preview removes the match, disables Apply and says to preview again");
        hub.RecipeText = good;
        Check(!hub.ApplyRecipeCommand.CanExecute(null), "putting the old text back does not bring the old preview back");
        await hub.PreviewRecipeCommand.RunAsync();
        Check(hub.ApplyRecipeCommand.CanExecute(null), "a fresh preview of the same text can be applied");

        // AH56 voice. Typed work is never changed by a failed, empty or cancelled recording; nothing is sent by making a draft.
        long sentBefore = CheckpointJ.One<long>(db, "SELECT count(*) FROM attempts WHERE sent_at IS NOT NULL"); int asked = hub.Responder?.Requests ?? 0;
        hub.InstructionText = "keep me";
        await hub.VoiceCommand.RunAsync();
        Check(hub.InstructionText == "keep me" && hub.VoiceStatus.Contains("cannot capture audio") && !hub.VoiceListening, "with no microphone capture, push-to-talk says so and the typed message is untouched");
        hub.Mic = new DeniedMicrophone();
        await hub.VoiceCommand.RunAsync();
        Check(hub.InstructionText == "keep me" && hub.VoiceStatus.Contains("turned off") && hub.VoiceStatus.Contains("what you typed is unchanged"), "denied microphone permission is explained and the typed message is untouched");

        var scripted = new ScriptedTranscriber("Please add a title.");
        hub.Mic = new FixtureMicrophone(Wav.Tone(1.0)); hub.Transcriber = null;
        var r0 = hub.VoiceCommand.RunAsync(); await CheckpointJ.Until(() => hub.VoiceListening, 10000, "listening"); await hub.VoiceCommand.RunAsync(); await r0;
        Check(hub.InstructionText == "keep me" && hub.VoiceStatus.Contains("no speech-to-text"), "a recording with no transcriber is discarded with a reason and the typed message is untouched");

        hub.Transcriber = scripted;
        var run = hub.VoiceCommand.RunAsync(); await CheckpointJ.Until(() => hub.VoiceListening, 10000, "listening");
        Check(hub.VoiceStatus.Contains("Listening") && hub.VoiceStatus.Contains(hub.ComposerRecipient) && hub.VoiceButtonLabel.StartsWith("Stop") && hub.InstructionText == "keep me", "while listening the status names the visible recipient and the typed message is untouched");
        await hub.VoiceCancelCommand.RunAsync(); await run;
        Check(hub.InstructionText == "keep me" && hub.VoiceStatus.Contains("cancelled") && scripted.Calls == 0 && !hub.VoiceListening, "cancelling discards the clip before transcription and keeps the typed message");

        run = hub.VoiceCommand.RunAsync(); await CheckpointJ.Until(() => hub.VoiceListening, 10000, "listening again");
        await hub.VoiceCommand.RunAsync(); await run;
        Check(hub.InstructionText == "keep me\nPlease add a title." && hub.ComposerNote.Contains("not sent") && hub.ComposerNote.Contains(hub.ComposerRecipient) && !hub.VoiceListening, "stopping makes an editable draft after the typed text, with a note saying who gets it and that it is not sent");
        Check(CheckpointJ.One<long>(db, "SELECT count(*) FROM attempts WHERE sent_at IS NOT NULL") == sentBefore && (hub.Responder?.Requests ?? 0) == asked, "making a draft sent nothing: no attempt was sent and the responder saw no new request");
        hub.InstructionText = "Please add a heading."; // the owner edits it
        Check(hub.SendInstructionCommand.CanExecute(null) && hub.PreviewInstructionCommand.CanExecute(null), "the draft is ordinary composer text: Preview and Send are the normal way to send it");

        hub.Mic = new FixtureMicrophone([1, 2, 3, 4]); hub.InstructionText = "keep me";
        run = hub.VoiceCommand.RunAsync(); await CheckpointJ.Until(() => hub.VoiceListening, 10000, "listening bad clip"); await hub.VoiceCommand.RunAsync(); await run;
        Check(hub.InstructionText == "keep me" && hub.VoiceStatus.Contains("not audio"), "a clip that is not audio is refused with a reason and the typed message is untouched");

        // Review correction: a transcript that finishes after the owner changed the recipient is not added to the new draft
        var gate = new GateTranscriber(); hub.Transcriber = gate; hub.Mic = new FixtureMicrophone(Wav.Tone(1.0));
        hub.RecipientIndex = 0; hub.InstructionText = "first draft"; string from = hub.ComposerRecipient;
        run = hub.VoiceCommand.RunAsync(); await CheckpointJ.Until(() => hub.VoiceListening, 10000, "listening for the late transcript");
        var stop = hub.VoiceCommand.RunAsync(); await CheckpointJ.Until(() => gate.Started, 10000, "transcription pending");
        hub.RecipientIndex = 1; hub.InstructionText = "second draft";
        gate.Finish("late words"); await stop; await run;
        Check(hub.InstructionText == "second draft" && hub.VoiceStatus.Contains("not added") && hub.VoiceStatus.Contains("late words") && hub.VoiceStatus.Contains(from) && !hub.ComposerNote.Contains("Voice draft"), "a transcript finishing after the recipient changed is not added to the new message; the status says so, names the original recipient and keeps the words");
        hub.RecipientIndex = 0; hub.InstructionText = "stay";
        run = hub.VoiceCommand.RunAsync(); await CheckpointJ.Until(() => hub.VoiceListening, 10000, "listening on the same recipient");
        stop = hub.VoiceCommand.RunAsync(); await CheckpointJ.Until(() => gate.Started, 10000, "second transcription pending"); gate.Finish("same place"); await stop; await run;
        Check(hub.InstructionText == "stay\nsame place", "with nothing changed the late transcript still lands in its own message");
        await hub.ReleaseWriteLockAsync();
        hub.Responder?.Dispose();
    }

    private sealed class GateTranscriber : ITranscriber
    {
        private TaskCompletionSource<string> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Started { get; private set; }
        public Task<string> TranscribeAsync(byte[] wav, CancellationToken ct) { Started = true; return tcs.Task; }
        public void Finish(string text) { tcs.SetResult(text); tcs = new(TaskCreationOptions.RunContinuationsAsynchronously); Started = false; }
    }
}
