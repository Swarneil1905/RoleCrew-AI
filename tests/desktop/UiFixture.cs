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
            ["debate-analyst"] = "turns: [[{text: 'North has twelve returns in two hundred orders (North!B2).'}]]",
            ["debate-skeptic"] = "turns: [[{text: 'Compare rates because order volumes differ.'}]]",
            ["debate-editor"] = """turns: [[{text: "South returned 10% (South!B2), compared with 6% at North (North!B2).\nHuddle complete"}]]"""
        }, timeline, timeline.NextId);
    }

    internal static async Task SeedAsync(string name, RunService runs, CrewLibrary crews)
    {
        if (name == "empty-profile" || runs.List().Count != 0) return;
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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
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
}
