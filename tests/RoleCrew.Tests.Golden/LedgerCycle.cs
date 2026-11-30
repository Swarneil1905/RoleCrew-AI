using System.Text;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.EventStore;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private sealed class FixedClock : TimeProvider
    {
        private long tick;
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero).AddMinutes(Interlocked.Increment(ref tick));
    }

    // Ledger events from the production write path, committed as tests/shared/ledger-cycle.json for the renderer's tests:
    // an agent revises the goal and records a decision through its turn, an older journal's system/ledger entry, then
    // RecordRound's full stall cycle (three stalls re-plan, three more ask the owner).
    private static void LedgerCycleChecks(bool update)
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-ledger-cycle-");
        try
        {
            var store = new SqliteEventStore(Path.Combine(folder.FullName, "events.db"));
            var ids = 0;
            var ledger = new LedgerService(store, new FixedClock(), () => "ledger-" + Interlocked.Increment(ref ids));
            EventData Owner(string id, string type, object payload) =>
                new(id, type, new("user", "owner"), DateTimeOffset.UnixEpoch, JsonSerializer.SerializeToElement(payload));
            store.Append("r", 0, Owner("c", "run.created", new { crewId = "crew", crewSnapshotHash = "h", goal = "Draft the Q3 report", workspace = "w" }),
                Owner("s", "run.state_changed", new { from = "planned", to = "running", reason = "start" }));
            var lease = store.Acquire("r", "t1", "lead", "p", TimeSpan.FromHours(1), AttemptEffect.ReadOnly);
            ledger.ApplyUpdate("r", "goal", "set", "Draft and verify the Q3 report", lease, "lead");
            ledger.ApplyUpdate("r", "plan", "set", "[{\"id\":\"collect\",\"text\":\"Collect data\",\"owner\":\"lead\"}]", lease, "lead");
            ledger.ApplyUpdate("r", "decisions", "append", "Use the March export", lease, "lead");
            LedgerThrows(() => ledger.ApplyUpdate("r", "facts", "append", "x", lease, "analyst"), "an agent cannot write through another agent's turn");
            store.Complete(lease);
            // What older journals recorded for every ledger write, agent or automatic.
            store.Append("r", store.LastSequence("r"), new EventData("legacy", "rolecrew.ledger.updated", new("system", "ledger"),
                new DateTimeOffset(2026, 11, 28, 9, 30, 0, TimeSpan.Zero),
                JsonSerializer.SerializeToElement(new { section = "decisions", op = "append", value = "Keep totals in USD" })));
            var actions = Enumerable.Range(0, 6).Select(_ => ledger.RecordRound("r", advanced: false, () => JsonSerializer.SerializeToElement(new
            {
                approvalId = "stall-question", turnId = (string?)null, agentId = (string?)null, previewId = (string?)null,
                kind = "ask_human", files = Array.Empty<string>(), estUsd = (string?)null, detail = "Still stalled", rule = "Needs you"
            }))).ToArray();
            LedgerExpect(actions.SequenceEqual([StallAction.None, StallAction.None, StallAction.Replan, StallAction.None, StallAction.None,
                StallAction.AskHuman]), "three stalls re-plan and three more ask the owner");

            var events = store.Read("r").Where(e => e.Data.Type == "rolecrew.ledger.updated").Select(e => new
            {
                seq = e.Seq, type = e.Data.Type, actor = new { kind = e.Data.Actor.Kind, id = e.Data.Actor.Id }, at = e.Data.At,
                payload = e.Data.Payload
            });
            var actual = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(events, new JsonSerializerOptions { WriteIndented = true }).ReplaceLineEndings("\n") + "\n");
            var path = Path.GetFullPath(Path.Combine(Project, "..", "shared", "ledger-cycle.json"));
            if (update) { File.WriteAllBytes(path, actual); Console.WriteLine("Updated " + path); return; }
            if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(actual))
                throw new Exception("tests/shared/ledger-cycle.json differs from the ledger write path. Review, then run --update-golden.");
            Console.WriteLine("PASS ledger write path matches the committed renderer fixture");
        }
        finally { folder.Delete(true); }
    }
}
