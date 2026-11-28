using System.Text.Json;
using RoleCrew.Domain;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Runtimes.Fake;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private static async Task AutonomyChecks()
    {
        const string script = """
            turns:
            - - permission: {kind: write, detail: First write, paths: [a.md]}
              - permission: {kind: write, detail: Second write, paths: [b.md]}
              - permission: {kind: command, detail: Run tests}
              - permission: {kind: spawn, detail: Start a helper}
              - permission: {kind: budget, detail: Past half the budget}
              - permission: {kind: everyStep, detail: Anything else}
              - text: Done
            """;
        var all = new[] { "write", "write", "command", "spawn", "budget", "every_step" };
        var expected = new Dictionary<AutonomyLevel, string[]>
        {
            [AutonomyLevel.WatchOnly] = [],
            [AutonomyLevel.ApproveKeySteps] = ["write", "command", "spawn", "budget"],
            [AutonomyLevel.ApproveEverything] = all,
        };
        foreach (var (level, asked) in expected)
        {
            var folder = Path.Combine(Path.GetTempPath(), "rolecrew-autonomy-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                using var engine = new RunService(folder, _ => new FakeRuntime(new Dictionary<string, string> { ["assistant"] = script },
                    TimeProvider.System, () => Guid.NewGuid().ToString("N")));
                var run = engine.Start("ollama:auto", "repo", "Do the work", 200000, 0, level).RunId;
                var preview = engine.Preview(run);
                engine.Approve(preview.PreviewId, preview.ConsentScope);
                var seen = new List<string>();
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                while (engine.Get(run).State is not ("completed" or "failed" or "cancelled"))
                {
                    var row = engine.PendingApprovals(run).FirstOrDefault(x => x.TryGetProperty("turnId", out _));
                    if (row.ValueKind == JsonValueKind.Undefined) { await Task.Delay(10, limit.Token); continue; }
                    seen.Add(row.GetProperty("kind").GetString()!);
                    engine.Decide(row.GetProperty("approvalId").GetString()!, "approve", null, null, null);
                }
                var store = new SqliteEventStore(Path.Combine(folder, "events.db"));
                var events = store.Read(run);
                if (engine.Get(run).State != "completed" || !seen.SequenceEqual(asked))
                    throw new Exception($"{level}: owner asked [{string.Join(",", seen)}], expected [{string.Join(",", asked)}], state {engine.Get(run).State} {string.Join(";", events.TakeLast(3).Select(x => x.Data.Type + x.Data.Payload))}.");
                // Skipped prompts still leave a decided journal row and the write fence.
                if (events.Count(x => x.Data.Type == "rolecrew.approval.decided") != 1 + all.Length)
                    throw new Exception($"{level}: every approval needs a recorded decision.");
                var decided = events.Where(x => x.Data.Type == "rolecrew.approval.decided").Skip(1).ToArray();
                var automatic = decided.Where(x => x.Data.Actor.Kind == "system").ToArray();
                if (automatic.Length != all.Length - asked.Length ||
                    automatic.Any(x => x.Data.Payload.GetProperty("note").GetString()?.Contains("autonomy level") != true) ||
                    decided.Count(x => x.Data.Actor.Kind == "user") != asked.Length)
                    throw new Exception($"{level}: automatic decisions must be system-authored with a note; owner decisions stay owner-authored.");
                if (!events.Any(x => x.Data.Type == "rolecrew.turn.write_intent"))
                    throw new Exception($"{level}: approved write lost its write-intent fence.");
                if (events.First().Data.Payload.GetProperty("autonomy").GetString() is not { } stored ||
                    stored != level switch { AutonomyLevel.WatchOnly => "watch-only", AutonomyLevel.ApproveKeySteps => "approve-key-steps", _ => "approve-everything" })
                    throw new Exception($"{level}: run.created did not record the level.");
            }
            finally { Directory.Delete(folder, true); }
        }
        await CommandBeforeWrite();
        await LegacyAndRestart();
        Console.WriteLine("PASS autonomy levels gate first write, shell, spawn and budget with recorded decisions");
    }

    // An approved command also records write intent; it must not hide the real first write.
    private static async Task CommandBeforeWrite()
    {
        var folder = Path.Combine(Path.GetTempPath(), "rolecrew-autonomy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            const string script = """
                turns:
                - - permission: {kind: command, detail: Run tests}
                  - permission: {kind: write, detail: First write, paths: [a.md]}
                  - permission: {kind: write, detail: Second write, paths: [b.md]}
                  - text: Done
                """;
            using var engine = new RunService(folder, _ => new FakeRuntime(new Dictionary<string, string> { ["assistant"] = script },
                TimeProvider.System, () => Guid.NewGuid().ToString("N")));
            var run = engine.Start("ollama:auto", "repo", "Do the work", 200000, 0, AutonomyLevel.ApproveKeySteps).RunId;
            var preview = engine.Preview(run);
            engine.Approve(preview.PreviewId, preview.ConsentScope);
            var seen = new List<string>();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (engine.Get(run).State is not ("completed" or "failed" or "cancelled"))
            {
                var row = engine.PendingApprovals(run).FirstOrDefault(x => x.TryGetProperty("turnId", out _));
                if (row.ValueKind == JsonValueKind.Undefined) { await Task.Delay(10, limit.Token); continue; }
                seen.Add(row.GetProperty("kind").GetString()!);
                engine.Decide(row.GetProperty("approvalId").GetString()!, "approve", null, null, null);
            }
            if (engine.Get(run).State != "completed" || !seen.SequenceEqual(["command", "write"]))
                throw new Exception($"command then write: owner asked [{string.Join(",", seen)}], expected [command,write].");
        }
        finally { Directory.Delete(folder, true); }
    }

    private static async Task LegacyAndRestart()
    {
        foreach (var json in new[] { "{}", "{\"autonomy\":null}", "{\"autonomy\":\"bogus\"}", "{\"autonomy\":\"approve-key-steps\"}" })
            if (RunService.AutonomyFrom(JsonDocument.Parse(json).RootElement) != AutonomyLevel.ApproveKeySteps)
                throw new Exception("A run.created without a known level must keep approve-key-steps: " + json);
        if (RunService.AutonomyFrom(JsonDocument.Parse("{\"autonomy\":\"watch-only\"}").RootElement) != AutonomyLevel.WatchOnly)
            throw new Exception("watch-only did not parse.");
        var folder = Path.Combine(Path.GetTempPath(), "rolecrew-autonomy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string run;
            RunService Open() => new(folder, _ => new FakeRuntime(new Dictionary<string, string> { ["assistant"] = "turns: [[{text: Hi}]]" },
                TimeProvider.System, () => Guid.NewGuid().ToString("N")));
            using (var first = Open()) run = first.Start("ollama:auto", "repo", "Hi", 1000, 0, AutonomyLevel.ApproveEverything).RunId;
            using var restarted = Open();
            new SqliteEventStore(Path.Combine(folder, "events.db")).Rebuild();
            if (restarted.AutonomyOf(run) != AutonomyLevel.ApproveEverything)
                throw new Exception("The level did not survive restart and replay.");
        }
        finally { Directory.Delete(folder, true); }
        await Task.CompletedTask;
    }
}
