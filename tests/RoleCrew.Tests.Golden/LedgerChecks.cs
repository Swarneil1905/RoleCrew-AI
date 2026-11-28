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
                ledger.SetNextSpeaker("r", "analyst");
                Expect(ledger.RecordRound("r", advanced: false) == StallAction.None && ledger.Read("r").Progress.StallCount == 1, "stall 1");
                Expect(ledger.RecordRound("r", advanced: true) == StallAction.None && ledger.Read("r").Progress.StallCount == 0, "progress resets stalls");
                ledger.RecordRound("r", false); ledger.RecordRound("r", false);
                Expect(ledger.RecordRound("r", false) == StallAction.Replan, "third stall re-plans first");
                Expect(ledger.Read("r").Progress.StallCount == 0 && ledger.Read("r").Decisions.Any(d => d.Contains("re-plan")), "replan resets count and records decision");
                ledger.RecordRound("r", false); ledger.RecordRound("r", false);
                Expect(ledger.RecordRound("r", false) == StallAction.AskHuman, "next third stall asks the owner");
                var lease = store.Acquire("r", "t1", "lead", "p", TimeSpan.FromMinutes(1), AttemptEffect.ReadOnly);
                ledger.RecordRound("r", false, lease); ledger.RecordRound("r", false, lease);
                Expect(ledger.RecordRound("r", false, lease) == StallAction.Replan, "second cycle re-plans again");
                ledger.RecordRound("r", false, lease); ledger.RecordRound("r", false, lease);
                Expect(ledger.RecordRound("r", false, lease) == StallAction.AskHuman && store.PendingApprovals("r").Count == 1 &&
                    store.Snapshot("r").State == "awaiting_approval", "ask_human uses the approval journal");
                Expect(store.Read("r").Count(e => e.Data.Type == "rolecrew.ledger.updated") >= 8, "writes LedgerUpdated events");
            }
            // Restart: a new store and service rebuild identical state from the journal.
            var reopened = new SqliteEventStore(db);
            var restored = new LedgerService(reopened).Read("r");
            Expect(restored.Goal == "Ship the report" && restored.Facts.Single() == "Data is in sales.csv" &&
                restored.Plan.SequenceEqual(["collect", "write"]) && restored.Progress.NextSpeaker == "analyst" &&
                restored.Progress.Steps.Single(s => s.Id == "collect").Status == "done", "ledger survives restart");
            reopened.Rebuild();
            var replayed = new LedgerService(reopened).Read("r");
            Expect(JsonSerializer.Serialize(replayed) == JsonSerializer.Serialize(restored), "ledger identical after projection replay");
            Expect(new LedgerService(reopened).RecordRound("r", false) == StallAction.None, "stall count continues after restart");
            Console.WriteLine("PASS ledger service");
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    private static void Expect(bool ok, string name) { if (!ok) throw new Exception("Ledger check failed: " + name); }
}
