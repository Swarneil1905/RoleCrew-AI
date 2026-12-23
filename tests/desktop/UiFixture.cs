using RoleCrew.Engine;
using RoleCrew.Runtimes.Fake;

namespace RoleCrew.Host;

internal static class UiFixture
{
    // The real writer compares this LF tool result with the owner's CRLF example in a private copy.
    private const string Cart = "def subtotal(price, quantity):\n    return price + quantity\n\ndef total(lines):\n    return sum(lines)\n";
    internal sealed class LineEditProvider : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var arguments = new { path = "cart.py", content = Cart.Replace("price + quantity", "price * quantity") };
            var call = new { function = new { name = "propose_write", arguments } };
            var wire = System.Text.Json.JsonSerializer.Serialize(new { done = true, done_reason = "stop", prompt_eval_count = 128,
                eval_count = 56, message = new { content = "", tool_calls = new[] { call } } });
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(wire + "\n") });
        }
    }

    internal sealed class ReplyProvider : HttpMessageHandler
    {
        private int attempt;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var content = ++attempt switch { 1 => "", 2 => "Your return is eligible", _ => "Your return is eligible for a refund." };
            var wire = System.Text.Json.JsonSerializer.Serialize(new { done = true, done_reason = attempt <= 2 ? "length" : "stop",
                message = new { content, thinking = "internal-only" }, prompt_eval_count = 127, eval_count = attempt <= 2 ? 4096 : 10 });
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(wire + "\n") });
        }
    }

    // The v0.3 status bar and model picker must be identical with or without Ollama on the test machine.
    // Feed the ordinary connection probe and catalog the same local provider responses.
    internal sealed class V03Provider : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var json = request.RequestUri?.AbsolutePath switch
            {
                "/api/version" => """{"version":"0.40.21"}""",
                "/api/tags" => """
                    {"models":[{"name":"qwen3:8b","size":5225388164},{"name":"qwen3.5:4b","size":3324173934},
                               {"name":"qwen3:4b","size":2497293931},{"name":"gemma3:4b","size":3350272403},
                               {"name":"qwen2.5:1.5b","size":986061892},{"name":"nomic-embed-text:latest","size":274302450}]}
                    """,
                "/api/show" => Show(await request.Content!.ReadAsStringAsync(ct)),
                _ => throw new HttpRequestException("Unexpected fixture provider request.")
            };
            return new HttpResponseMessage { Content = new StringContent(json) };
        }

        private static string Show(string request)
        {
            using var body = System.Text.Json.JsonDocument.Parse(request);
            return body.RootElement.GetProperty("model").GetString() switch
            {
                "qwen3:8b" => """{"capabilities":["completion","tools","thinking"],"model_info":{"qwen3.context_length":40960}}""",
                "qwen3.5:4b" => """{"capabilities":["completion","vision","tools","thinking"],"model_info":{"qwen35.context_length":262144}}""",
                "qwen3:4b" => """{"capabilities":["completion","tools","thinking"],"model_info":{"qwen3.context_length":262144}}""",
                "gemma3:4b" => """{"capabilities":["completion","vision"],"model_info":{"gemma3.context_length":131072}}""",
                "qwen2.5:1.5b" => """{"capabilities":["completion","tools"],"model_info":{"qwen2.context_length":32768}}""",
                "nomic-embed-text:latest" => """{"capabilities":["embedding"],"model_info":{"nomic-bert.context_length":2048}}""",
                _ => throw new HttpRequestException("Unknown fixture model.")
            };
        }
    }

    internal static RoleCrew.Protocol.SetupChecks V03Checks()
    {
        static RoleCrew.Protocol.SetupCheck Item(string name, string? detail = null) => new()
        {
            Name = name, Available = detail != null, Detail = detail ?? "Not installed",
            Status = detail == null ? RoleCrew.Protocol.SetupStatus.Missing : RoleCrew.Protocol.SetupStatus.Found, Fix = ""
        };
        return new() { Checks = [Item("Ollama", "Version 0.15"), Item("Git", "git version 2.53"), Item("Claude Code", "Signed in"),
            Item("Codex"), Item("Gemini CLI")] };
    }

    internal sealed class Timeline(string profile) : TimeProvider
    {
        // Each restarted host gets a new namespace. Two independent first launches both start at zero.
        private readonly long generation = BeginSession(profile);
        private long sequence;
        private sealed record Anchor(DateTimeOffset At, long Sequence);
        private Anchor? anchor;
        internal string NextId() => $"{generation:x16}{Interlocked.Increment(ref sequence):x16}";
        // A seeder can move the clock to a chosen moment (mockup-v03 dates runs days apart); it still advances 125 ms per id.
        // One immutable anchor, so runtime threads never see half of a move.
        internal void Pin(DateTimeOffset at) => Volatile.Write(ref anchor, new Anchor(at, Interlocked.Read(ref sequence)));
        public override DateTimeOffset GetUtcNow() => Volatile.Read(ref anchor) is { } pin
            ? pin.At.AddMilliseconds(125 * (Interlocked.Read(ref sequence) - pin.Sequence))
            : new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero).AddDays(generation).AddMilliseconds(125 * Interlocked.Read(ref sequence));

        private static long BeginSession(string profile)
        {
            var file = Path.Combine(profile, "fixture-session");
            long session = File.Exists(file) ? long.Parse(File.ReadAllText(file)) + 1 : 0;
            File.WriteAllText(file, session.ToString());
            return session;
        }
    }
    internal static void RequireTemporaryProfile(string path)
    {
        var directory = new DirectoryInfo(path);
        if (!directory.Exists || !directory.Name.StartsWith("rolecrew-ui-fixture-", StringComparison.Ordinal) ||
            !string.Equals(directory.Parent?.FullName, Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) ||
            directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new ArgumentException("UI fixtures require a new temporary desktop profile.");
    }

    internal static FakeRuntime Runtime(Timeline timeline, string fixture)
    {
        var scripts = new Dictionary<string,string> {
            ["patch-author"] = """
                turns:
                - - text: Include refunded units once per receipt.
                  - patch: {path: tests/ReturnsTests.cs, added: 3, removed: 0, state: applied, unified: "@@ -20,0 +21,3 @@\n+[Fact]\n+public void SubtractsReturnedUnits() =>\n+    Assert.Equal(7, Returns.Net(10, 3));"}
                  - patch: {id: fix, path: src/Returns.cs, added: 1, removed: 1, unified: "@@ -8 +8 @@\n-return shipped;\n+return shipped - returned;"}
                  - permission: {kind: Write, detail: Apply the returns calculation fix, paths: [src/Returns.cs], proposal: fix}
                """,
            ["patch-reviewer"] = "turns: [[{text: Review completed.}]]",
            ["lead"] = "turns: [[{text: 'Plan: the first row is lost on read. I suspect a byte order mark on the header. Researcher, find every read site. Engineer, fix it once the sites are known, test first.'}]]",
            ["researcher"] = "turns: [[{text: 'Two read sites in SalesData (Sales.cs:131 and :418) read the header without stripping a byte order mark.'}]]",
            ["engineer"] = """
                turns:
                - - text: "Decision: strip the mark once, when the file is opened. I added a failing test first."
                  - patch: {id: bom, path: core/Sales.cs, added: 4, removed: 2, unified: "@@ -129 +129 @@\n-var header = reader.ReadLine();\n+var header = StripBom(reader.ReadLine());\n@@ -418 +418,4 @@\n-var cols = first.Split(',');\n+var cols = StripBom(first)!.Split(',');\n+static string? StripBom(string? line) =>\n+    line is { Length: > 0 } && line[0] == '\\uFEFF' ? line[1..] : line;"}
                  - permission: {kind: Write, detail: Apply the byte order mark fix to Sales.cs, paths: [core/Sales.cs], proposal: bom}
                """,
            ["draft-writer"] = "turns: [[{text: 'Rotation steps drafted: create the new key, move traffic, retire the old key.'}]]",
            ["draft-critic"] = "turns: [[{text: 'Add the rollback step and who approves it.'}]]",
            ["debate-analyst"] = "turns: [[{text: 'North has twelve returns in two hundred orders (North!B2).'}]]",
            ["debate-skeptic"] = "turns: [[{text: 'Compare rates because order volumes differ.'}]]",
            ["debate-editor"] = """turns: [[{text: "South returned 10% (South!B2), compared with 6% at North (North!B2).\nHuddle complete"}]]""",
            ["assistant"] = "turns: [[{text: Working on the checklist.}]]",
            ["flaky"] = "turns: [[{error: malformed_tool_call}]]",
            // mockup-v03: still working when the screen is captured.
            ["donor-analyst"] = "turns: [[{delayMs: 3600000}, {text: Brief drafted.}]]"
        };
        if (fixture == "marker-check")
            scripts["debate-editor"] = """turns: [[{text: "South returned 10% (South!B2), compared with 6% at North (North!B2).\n**Huddle complete**\n\n"}]]""";
        if (fixture == "mockup-v03") // The v0.3 run canvas: the skeptic asks first, then patch-author answers and asks to write.
            foreach (var (id, script) in new Dictionary<string,string> {
                ["debate-skeptic"] = "turns: [[{text: 'Are refunds already deduplicated upstream? If they are, the fix belongs there.'}]]",
                ["patch-author"] = """
                    turns:
                    - - tool: {name: read_file, args: '{"path":"src/Returns.cs"}'}
                      - tool: {name: read_file, args: '{"path":"tests/ReturnsTests.cs"}'}
                      - tool: {name: run_tests, args: '{"filter":"RefundedUnitsCountOncePerReceipt"}'}
                      - text: "They are not. `Returns.cs` adds refunded units for each line. I wrote a failing test first."
                      - patch: {path: tests/ReturnsTests.cs, added: 9, removed: 0, state: applied, unified: "@@ -40,0 +41,9 @@\n+[Fact]\n+public void RefundedUnitsCountOncePerReceipt() =>\n+    Assert.Equal(2, Returns.Refunded(TwoLineReceipt));"}
                      - patch: {id: fix, path: src/Returns.cs, added: 14, removed: 3, unified: "@@ -12 +12 @@\n-refunded += line.Quantity;\n+refunded += receipt.RefundedUnits;"}
                      - permission: {kind: Write, detail: Apply the fix, paths: [src/Returns.cs], proposal: fix}
                    """
            }) scripts[id] = script;
        if (fixture == "mockup-v02") // The v0.2 mockups name the crew Lead, Researcher and Reviewer.
            foreach (var (id, script) in new Dictionary<string,string> {
                ["lead"] = """
                    turns:
                    - - text: "Decision: strip the byte-order mark once at file open. I added a failing test first."
                      - patch: {id: bom, path: Sales.cs, added: 8, removed: 3, unified: "@@ -129 +129 @@\n-var header = reader.ReadLine();\n+var header = StripBom(reader.ReadLine());"}
                      - patch: {id: bom-test, path: SalesChecks.cs, added: 6, removed: 0, unified: "@@ -20,0 +21,6 @@\n+[Fact]\n+public void ImportKeepsFirstRow() =>\n+    Assert.Equal(3, Import(\"id\\n1\\n2\\n3\").Rows);"}
                      - permission: {kind: Write, detail: Write Sales.cs and SalesChecks.cs, paths: [Sales.cs, SalesChecks.cs], proposal: bom}
                    """,
                ["researcher"] = "turns: [[{text: 'Report: Sales.cs:131 and Sales.cs:418 read the header without stripping U+FEFF.'}]]",
                ["reviewer"] = "turns: [[{text: Review completed.}]]"
            }) scripts[id] = script;
        return new(scripts, timeline, timeline.NextId);
    }

    internal static async Task SeedAsync(string name, RunService runs, CrewLibrary crews, ProfileConnections? connections = null, string? profile = null,
        Timeline? timeline = null)
    {
        if (name == "empty-profile" || runs.List().Count != 0) return;
        if (name == "mockup-v03")
        {
            await SeedV03Async(runs, crews, timeline!, profile!);
            connections!.List(); // First access seeds the default Ollama connection.
            connections.SetEnabled("ollama", "qwen2.5:1.5b", false);
            return;
        }
        if (name == "showcase") { await SeedShowcaseAsync(runs, crews, connections!, profile!); return; }
        if (name == "mockup-v02") { await SeedMockupAsync(runs, crews, connections!, profile!); return; }
        var debate = name == "analyst-debate-done";
        const string crew = "bug-fix-fixture";
        if (!debate)
            crews.Save(crew, """
                name: bug-fix-fixture
                mode: huddle
                speakerSelection: round-robin
                autonomy: approve-everything
                main: {agent: patch-author, access: write}
                subagents: [{agent: patch-reviewer}, {agent: debate-skeptic}]
                """, default);
        var goal = debate
            ? "Compare warehouse returns.\nNorth!B2 = 12 returns from 200 orders\nSouth!B2 = 9 returns from 90 orders"
            : "Fix the returns calculation";
        var run = runs.Start("ollama:fixture", "Warehouse", goal, null, 0, crews, debate ? "analyst-debate" : crew).RunId;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        int count = debate ? 3 : 1;
        for (int i = 0; i < count; ++i)
        {
            var packet = runs.Preview(run);
            runs.Approve(packet.PreviewId, packet.ConsentScope);
            if (debate) await runs.WaitAsync(run).WaitAsync(timeout.Token);
            else while (!runs.PendingApprovals(run).Any(row => row.GetProperty("kind").GetString() == "write"))
                await Task.Delay(20, timeout.Token);
        }
        if (runs.Get(run).State != (debate ? "completed" : "awaiting_approval"))
            throw new InvalidDataException("Fixture run did not reach its expected state.");
    }

    // README and docs captures: a mixed-model crew with a researcher that finished, a lead waiting to write, and one earlier run.
    private static async Task SeedShowcaseAsync(RunService runs, CrewLibrary crews, ProfileConnections connections, string profile)
    {
        connections.Add("anthropic", "https://api.anthropic.com", "Anthropic");
        connections.Add("openai", "https://api.openai.com", "OpenAI");
        var agents = Directory.CreateDirectory(Path.Combine(profile, ".rolecrew", "agents")).FullName;
        foreach (var (id, text) in new[] { ("lead", "Plan the fix and split the work."),
            ("researcher", "Find every place the bug can come from. Read only."), ("engineer", "Write the fix and its test."),
            ("draft-writer", "Draft the document."), ("draft-critic", "Point out what the draft is missing."), ("flaky", "Rename modules.") })
            File.WriteAllText(Path.Combine(agents, id + ".md"), $"---\nname: {id}\ndescription: {text}\nmodel: inherit\n---\n{text}\n");
        crews.Save("bug-fix", """
            name: bug-fix
            mode: huddle
            speakerSelection: round-robin
            autonomy: approve-everything
            main: {agent: lead, access: read, connection: anthropic, model: claude-sonnet-4-5}
            subagents:
            - {agent: researcher, access: read, connection: ollama, model: "qwen3:8b"}
            - {agent: engineer, access: write, connection: openai, model: gpt-5}
            """, default);
        var earlier = runs.Start("ollama:fixture", "Warehouse", "Compare warehouse returns.\nNorth!B2 = 12 returns from 200 orders\nSouth!B2 = 9 returns from 90 orders",
            null, 0, crews, "analyst-debate").RunId;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        for (int i = 0; i < 3; ++i)
        {
            var packet = runs.Preview(earlier);
            runs.Approve(packet.PreviewId, packet.ConsentScope);
            await runs.WaitAsync(earlier).WaitAsync(timeout.Token);
        }
        runs.Accept(earlier); // the owner accepted the earlier run, so it reads Done
        using (var endings = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
            await SeedEndingsAsync(runs, crews, endings.Token);
        // A real repository, so the writer gets its worktree and branch the way a live run does.
        var billing = Directory.CreateDirectory(Path.Combine(profile, "billing")).FullName;
        File.WriteAllText(Path.Combine(billing, "Sales.cs"), "var header = reader.ReadLine();\n");
        foreach (var args in new[] { "init -q", "add -A", "-c user.name=Fixture -c user.email=fixture@example.invalid -c commit.gpgsign=false commit -q -m seed" })
            using (var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", args) { WorkingDirectory = billing, CreateNoWindow = true })!)
                git.WaitForExit();
        var run = runs.Start("ollama:fixture", billing, "Excel CSV imports drop the first row. Fix with a test, keep it small.", 2_000_000, 5m, crews, "bug-fix").RunId;
        for (int i = 0; i < 3; ++i)
        {
            var packet = runs.Preview(run);
            runs.Approve(packet.PreviewId, packet.ConsentScope);
            if (i < 2) await runs.WaitAsync(run).WaitAsync(timeout.Token);
            else while (!runs.PendingApprovals(run).Any(row => row.GetProperty("kind").GetString() == "write"))
                await Task.Delay(20, timeout.Token);
        }
        if (runs.Get(run).State != "awaiting_approval") throw new InvalidDataException("Showcase run did not reach its expected state.");
    }

    // The sample data of the v0.2 mockups (UI-51): the Bug fix crew, two connected providers, and the runs the sidebar lists.
    private static async Task SeedMockupAsync(RunService runs, CrewLibrary crews, ProfileConnections connections, string profile)
    {
        connections.Add("anthropic", "https://api.anthropic.com", "Anthropic");
        connections.Add("openrouter", "https://openrouter.ai/api/v1", "OpenRouter");
        var agents = Directory.CreateDirectory(Path.Combine(profile, ".rolecrew", "agents")).FullName;
        foreach (var (id, text) in new[] { ("lead", "Plan the fix, hand research to Researcher, write a failing test first, keep the patch small."),
            ("researcher", "Find every place the bug can come from. Read only."), ("reviewer", "Review the diff and run the checks.") })
            File.WriteAllText(Path.Combine(agents, id + ".md"), $"---\nname: {id}\ndescription: {text}\nmodel: inherit\n---\n{text}\n");
        crews.Save("bug-fix", """
            name: bug-fix
            mode: delegation
            autonomy: approve-key-steps
            main: {agent: lead, access: write, connection: anthropic, model: claude-sonnet-5-5}
            subagents:
            - {agent: researcher, access: read, connection: ollama, model: "qwen3:14b"}
            - {agent: reviewer, access: read, connection: ollama, model: "llama3.1:8b"}
            """, default);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        // The debate crew's editor cites these cells, so the goal carries them under its title line.
        var done = runs.Start("ollama:fixture", "Runbooks", "Vault key rotation docs\nNorth!B2 = 12 returns from 200 orders\nSouth!B2 = 9 returns from 90 orders",
            null, 0, crews, "analyst-debate").RunId;
        for (int i = 0; i < 3; ++i)
        {
            var packet = runs.Preview(done);
            runs.Approve(packet.PreviewId, packet.ConsentScope);
            await runs.WaitAsync(done).WaitAsync(timeout.Token);
        }
        if (runs.Get(done).State != "completed") throw new InvalidDataException("Mockup debate run did not complete.");
        runs.Accept(done);
        var lease = runs.Start("ollama:fixture", "Leases", "Flaky lease test", null, 0, crews, null).RunId;
        var single = runs.Preview(lease);
        runs.Approve(single.PreviewId, single.ConsentScope);
        await runs.WaitAsync(lease).WaitAsync(timeout.Token);
        runs.Accept(lease);
        var repo = Directory.CreateDirectory(Path.Combine(profile, "sales-import")).FullName;
        File.WriteAllText(Path.Combine(repo, "Sales.cs"), "var header = reader.ReadLine();\n");
        File.WriteAllText(Path.Combine(repo, "SalesChecks.cs"), "// checks\n");
        foreach (var args in new[] { "init -q", "add -A", "-c user.name=Fixture -c user.email=fixture@example.invalid -c commit.gpgsign=false commit -q -m seed" })
            using (var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", args) { WorkingDirectory = repo, CreateNoWindow = true })!)
                git.WaitForExit();
        using var writing = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var run = runs.Start("ollama:fixture", repo, "CSV import drops the first row\nExcel CSV imports drop the first row. Fix it with a test and keep the change small.", 5_000_000, 5m, crews, "bug-fix").RunId;
        var first = runs.Preview(run);
        runs.Approve(first.PreviewId, first.ConsentScope);
        while (!runs.PendingApprovals(run).Any(row => row.GetProperty("kind").GetString() == "write")
            && runs.Get(run).State is not ("completed" or "failed" or "cancelled"))
            await Task.Delay(20, writing.Token);
        if (runs.Get(run).State != "awaiting_approval") throw new InvalidDataException("Mockup run did not reach its expected state.");
    }

    // The v0.3 canvas (RD-05). The gate reads the screen half a minute after this moment (clock in tests/desktop/v03-screens.cjs),
    // so ages read 2m, 1d and 3d.
    internal static readonly DateTimeOffset V03Now = new(2026, 11, 28, 6, 2, 0, TimeSpan.Zero);
    private static async Task SeedV03Async(RunService runs, CrewLibrary crews, Timeline timeline, string profile)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        async Task Finish(string run, int approvals)
        {
            for (int i = 0; i < approvals; ++i)
            {
                var packet = runs.Preview(run);
                runs.Approve(packet.PreviewId, packet.ConsentScope);
                await runs.WaitAsync(run).WaitAsync(timeout.Token);
            }
        }
        var folder = Directory.CreateDirectory(Path.Combine(profile, "returns-service")).FullName;
        var cart = Directory.CreateDirectory(Path.Combine(profile, "cart-service")).FullName;
        File.WriteAllText(Path.Combine(cart, "cart.py"), Cart.Replace("\n", "\r\n"));
        foreach (var args in new[] { "init -q -b main", "-c user.name=Fixture -c user.email=fixture@example.invalid -c commit.gpgsign=false commit --allow-empty -q -m seed" })
        {
            using var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", args) { WorkingDirectory = folder, CreateNoWindow = true })!;
            await git.WaitForExitAsync(timeout.Token);
            if (git.ExitCode != 0) throw new InvalidDataException("Could not prepare the New run fixture.");
        }
        timeline.Pin(V03Now.AddDays(-3).AddMinutes(-20));
        var vault = runs.Start("ollama:fixture", "Runbooks", "Vault key rotation docs\nNorth!B2 = 12 returns from 200 orders\nSouth!B2 = 9 returns from 90 orders",
            null, 0, crews, "analyst-debate").RunId;
        await Finish(vault, 3);
        timeline.Pin(V03Now.AddDays(-3).AddMinutes(-1));
        runs.Accept(vault);
        timeline.Pin(V03Now.AddDays(-1).AddMinutes(-10));
        var lease = runs.Start("ollama:fixture", "Leases", "Flaky lease test", null, 0, crews, null).RunId;
        await Finish(lease, 1);
        timeline.Pin(V03Now.AddDays(-1).AddMinutes(-1));
        runs.Accept(lease);
        var agents = Directory.CreateDirectory(Path.Combine(profile, ".rolecrew", "agents")).FullName;
        foreach (var (id, text) in new[] { ("donor-analyst", "Draft the donor retention brief."), ("draft-critic", "Point out what the draft is missing.") })
            File.WriteAllText(Path.Combine(agents, id + ".md"), $"---\nname: {id}\ndescription: {text}\nmodel: inherit\n---\n{text}\n");
        crews.Save("donor-brief", """
            name: donor-brief
            mode: huddle
            speakerSelection: round-robin
            autonomy: approve-everything
            main: {agent: donor-analyst, access: write}
            subagents: [{agent: draft-critic}]
            """, default);
        timeline.Pin(V03Now.AddMinutes(-12));
        var donor = runs.Start("ollama:fixture", "Development", "Q3 donor retention brief", null, 0, crews, "donor-brief").RunId;
        var start = runs.Preview(donor);
        runs.Approve(start.PreviewId, start.ConsentScope);
        // A huddle's main member speaks first, so the skeptic is main here: the conversation opens with its question (RD-05 part 3).
        crews.Save("bug-fix", """
            name: bug-fix
            mode: huddle
            speakerSelection: round-robin
            autonomy: approve-everything
            main: {agent: debate-skeptic, connection: ollama, model: "qwen3:4b"}
            subagents:
            - {agent: patch-author, access: write, connection: ollama, model: "qwen3:8b"}
            - {agent: patch-reviewer, connection: ollama, model: "gemma3:4b"}
            """, default);
        timeline.Pin(V03Now.AddMinutes(-2));
        var fix = runs.Start("ollama:fixture", "Warehouse", "Fix the returns calculation\nRefunded units are counted twice when a receipt has more than one line.",
            null, 0, crews, "bug-fix").RunId;
        var packet = runs.Preview(fix);
        runs.Approve(packet.PreviewId, packet.ConsentScope);
        // Each member runs on its own model, so each turn has its own dispatch to approve before patch-author asks to write.
        bool Writing() => runs.PendingApprovals(fix).Any(row => row.GetProperty("kind").GetString() == "write");
        while (!Writing())
        {
            if (runs.Get(fix).State == "awaiting_approval" && !Writing())
                try { var next = runs.Preview(fix); runs.Approve(next.PreviewId, next.ConsentScope); }
                catch (InvalidOperationException) { } // The write request arrived between the checks.
            await Task.Delay(20, timeout.Token);
        }
        // The plan the canvas shows as 2 of 4, set once the run waits for the owner, so no stall check sees an idle plan.
        runs.Ledger.SetPlan(fix, [new("plan", "Plan agreed", "debate-skeptic"), new("test", "Failing test written", "patch-author"),
            new("fix", "Apply the fix", "patch-author"), new("review", "Review by patch-reviewer", "patch-reviewer")]);
        runs.Ledger.SetStep(fix, "plan", StepStatus.Done);
        runs.Ledger.SetStep(fix, "test", StepStatus.Done);
        runs.Ledger.SetStep(fix, "fix", StepStatus.Working);
        // The running huddle keeps its original roster. Crews shows the saved setup for the next run.
        crews.Save("bug-fix", """
            name: bug-fix
            mode: huddle
            speakerSelection: round-robin
            autonomy: approve-everything
            description: One agent writes the patch and a test, another reviews it.
            main:
              agent: patch-author
              access: write
              connection: ollama
              model: "qwen3:8b"
              instructions: Write the smallest patch that fixes the goal, test first.
            subagents:
            - agent: patch-reviewer
              connection: ollama
              model: "gemma3:4b"
              instructions: Reviews every patch before you see it.
            - agent: debate-skeptic
              connection: ollama
              model: "qwen3:4b"
              instructions: Questions the plan before work starts.
            """, default, createOnly: false, expectedYaml: crews.Get("bug-fix", default).Yaml);
        if (runs.Get(donor).State is "completed" or "failed" or "cancelled" || runs.Get(fix).State != "awaiting_approval")
            throw new InvalidDataException("mockup-v03 runs did not reach their expected states.");
    }

    // One finished run for each way a run can stop or fail, so the screenshots show every ending.
    private static async Task SeedEndingsAsync(RunService runs, CrewLibrary crews, CancellationToken ct)
    {
        crews.Save("draft-review", """
            name: draft-review
            mode: huddle
            speakerSelection: round-robin
            autonomy: approve-everything
            maxRounds: 1
            main: {agent: draft-writer, access: write}
            subagents: [{agent: draft-critic, access: read}]
            """, default);
        crews.Save("rename", """
            name: rename
            mode: delegation
            autonomy: approve-everything
            main: {agent: flaky, access: write}
            subagents: [{agent: draft-critic, access: read}]
            """, default);
        var expected = new Dictionary<string, string>();
        var limited = runs.Start("ollama:fixture", "Runbooks", "Draft the key rotation runbook.", null, 0, crews, "draft-review").RunId;
        for (int i = 0; i < 2; ++i)
        {
            var packet = runs.Preview(limited);
            runs.Approve(packet.PreviewId, packet.ConsentScope);
            await runs.WaitAsync(limited).WaitAsync(ct);
        }
        expected[limited] = "round_limit";
        expected[runs.Start("ollama:fixture", "Support", "Summarize last quarter's support tickets.", 1, 0, crews, "draft-review").RunId] = "budget";
        var failing = runs.Start("ollama:fixture", "Billing", "Rename the billing module to invoicing.", null, 0, crews, "rename").RunId;
        var first = runs.Preview(failing);
        runs.Approve(first.PreviewId, first.ConsentScope);
        await runs.WaitAsync(failing).WaitAsync(ct);
        expected[failing] = "failed";
        if (runs.Get(failing).EndDetail != "The model call failed. Open Inspector for details.")
            throw new InvalidDataException("Fixture failed run failed for another reason: " + runs.Get(failing).EndDetail);
        var stalled = runs.Start("ollama:fixture", "Release", "Ship the release checklist.", 10_000_000, 0, crews, null).RunId;
        runs.Ledger.SetPlan(stalled, [new("tag", "Tag the release"), new("notes", "Publish the notes")]);
        var start = runs.Preview(stalled);
        runs.Approve(start.PreviewId, start.ConsentScope);
        // The scripted lead never advances the plan, so after re-planning the crew asks the owner how to continue.
        System.Text.Json.JsonElement? ask;
        while ((ask = runs.PendingApprovals(stalled).Cast<System.Text.Json.JsonElement?>()
            .FirstOrDefault(row => row!.Value.GetProperty("kind").GetString() == "ask_human")) == null)
        {
            if (runs.Get(stalled).State is "completed" or "failed" or "cancelled")
                throw new InvalidDataException("Fixture stall run ended before asking the owner: " + runs.Get(stalled).EndDetail);
            if (runs.PendingApprovals(stalled).Any(row => row.GetProperty("kind").GetString() == "every_step"))
            {
                var next = runs.Preview(stalled);
                runs.Approve(next.PreviewId, next.ConsentScope);
            }
            await Task.Delay(20, ct);
        }
        runs.Decide(ask.Value.GetProperty("approvalId").GetString()!, "reject", null, null, null);
        await runs.WaitAsync(stalled).WaitAsync(ct);
        expected[stalled] = "stalled";
        var stopped = runs.Start("ollama:fixture", "Onboarding", "Update the onboarding guide.", null, 0, crews, null).RunId;
        await runs.StopAsync(stopped);
        expected[stopped] = "owner_stopped";
        foreach (var (id, reason) in expected)
            if (runs.Get(id).EndReason != reason) throw new InvalidDataException($"Fixture run for {reason} ended as {runs.Get(id).EndReason ?? runs.Get(id).State}.");
    }
}
