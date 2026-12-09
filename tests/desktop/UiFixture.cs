using RoleCrew.Engine;
using RoleCrew.Runtimes.Fake;

namespace RoleCrew.Host;

internal static class UiFixture
{
    internal sealed class Timeline(string profile) : TimeProvider
    {
        // Each restarted host gets a new namespace. Two independent first launches both start at zero.
        private readonly long generation = BeginSession(profile);
        private long sequence;
        internal string NextId() => $"{generation:x16}{Interlocked.Increment(ref sequence):x16}";
        public override DateTimeOffset GetUtcNow() =>
            new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero).AddDays(generation).AddMilliseconds(125 * Interlocked.Read(ref sequence));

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

    internal static FakeRuntime Runtime(Timeline timeline)
    {
        return new(new Dictionary<string,string> {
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
            ["flaky"] = "turns: [[{error: malformed_tool_call}]]"
        }, timeline, timeline.NextId);
    }

    internal static async Task SeedAsync(string name, RunService runs, CrewLibrary crews, ProfileConnections? connections = null, string? profile = null)
    {
        if (name == "empty-profile" || runs.List().Count != 0) return;
        if (name == "showcase") { await SeedShowcaseAsync(runs, crews, connections!, profile!); return; }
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
