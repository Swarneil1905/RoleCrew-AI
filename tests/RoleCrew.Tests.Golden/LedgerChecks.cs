using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.EventStore;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private static void LedgerChecks()
    {
        var folder = Path.Combine(Path.GetTempPath(), "rolecrew-ledger-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var db = Path.Combine(folder, "events.db");
        try
        {
            EventData Owner(string id, string type, object payload) =>
                new(id, type, new("user", "owner"), DateTimeOffset.UnixEpoch, JsonSerializer.SerializeToElement(payload));
            var store = new SqliteEventStore(db);
            {
                store.Append("r", 0, Owner("c", "run.created", new { crewId = "crew", crewSnapshotHash = "h", goal = "g", workspace = "w" }),
                    Owner("s", "run.state_changed", new { from = "planned", to = "running", reason = "start" }));
                var ledger = new LedgerService(store);
                ledger.SetGoal("r", "Ship the report");
                ledger.AddFact("r", "Data is in sales.csv");
                ledger.SetPlan("r", ["collect", "write"]);
                ledger.AddDecision("r", "Use CSV");
                ledger.SetStep("r", "collect", "done");
                ledger.SetStep("r", "write", "working");
                ledger.SetStep("r", "collect", "verified");
                Expect(ledger.Read("r").Progress.Steps.Select(x => x.Id + ":" + x.Status).SequenceEqual(["collect:verified", "write:working"]),
                    "updating a step keeps its position");
                ledger.SetNextSpeaker("r", "analyst");
                Expect(ledger.RecordRound("r", advanced: false) == StallAction.None && ledger.Read("r").Progress.StallCount == 1, "stall 1");
                Expect(ledger.RecordRound("r", advanced: true) == StallAction.None && ledger.Read("r").Progress.StallCount == 0, "progress resets stalls");
                ledger.RecordRound("r", false); ledger.RecordRound("r", false);
                Expect(ledger.RecordRound("r", false) == StallAction.Replan, "third stall re-plans first");
                Expect(ledger.Read("r").Progress.StallCount == 0 && ledger.Read("r").Decisions.Any(d => d.Contains("re-plan")), "replan resets count and records decision");
                ledger.RecordRound("r", false); ledger.RecordRound("r", false);
                var before = ledger.Read("r").Progress;
                Refuses(() => ledger.RecordRound("r", false), "AskHuman without a lease is refused");
                Expect(ledger.Read("r").Progress == before || JsonSerializer.Serialize(ledger.Read("r").Progress) == JsonSerializer.Serialize(before),
                    "refused escalation leaves the ledger untouched");
                var lease = store.Acquire("r", "t1", "lead", "p", TimeSpan.FromMinutes(1), AttemptEffect.ReadOnly);
                Expect(ledger.RecordRound("r", false, lease) == StallAction.AskHuman && store.PendingApprovals("r").Count == 1 &&
                    store.Snapshot("r").State == "awaiting_approval", "ask_human uses the approval journal");
                // Run is now awaiting_approval: the next escalation cannot raise a request and must not lose the stall count.
                for (var i = 0; i < 3; i++) ledger.RecordRound("r", false, lease);
                ledger.RecordRound("r", false, lease); ledger.RecordRound("r", false, lease);
                var stalled = JsonSerializer.Serialize(ledger.Read("r").Progress);
                Refuses(() => ledger.RecordRound("r", false, lease), "escalation while an approval is pending is refused");
                Expect(JsonSerializer.Serialize(ledger.Read("r").Progress) == stalled && store.PendingApprovals("r").Count == 1,
                    "failed escalation keeps the stall count and adds no second approval");
                Expect(store.Read("r").Count(e => e.Data.Type == "rolecrew.ledger.updated") >= 8, "writes LedgerUpdated events");
            }
            // Restart: a new store and service rebuild identical state from the journal.
            var reopened = new SqliteEventStore(db);
            var restored = new LedgerService(reopened).Read("r");
            Expect(restored.Goal == "Ship the report" && restored.Facts.Single() == "Data is in sales.csv" &&
                restored.Plan.SequenceEqual(["collect", "write"]) && restored.Progress.NextSpeaker == "analyst" &&
                restored.Progress.Steps.Select(x => x.Id + ":" + x.Status).SequenceEqual(["collect:verified", "write:working"]), "ledger survives restart");
            reopened.Rebuild();
            var replayed = new LedgerService(reopened).Read("r");
            Expect(JsonSerializer.Serialize(replayed) == JsonSerializer.Serialize(restored), "ledger identical after projection replay");
            Expect(new LedgerService(reopened).RecordRound("r", true) == StallAction.None, "service keeps working after restart");
            Console.WriteLine("PASS ledger service");
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    private static void Refuses(Action work, string name)
    {
        try { work(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("Ledger check failed: " + name);
    }

    private static void Expect(bool ok, string name) { if (!ok) throw new Exception("Ledger check failed: " + name); }
}
