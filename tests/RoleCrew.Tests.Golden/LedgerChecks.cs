using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.EventStore;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private static JsonElement OwnerQuestion() => JsonSerializer.SerializeToElement(new
    {
        approvalId = Guid.NewGuid().ToString("N"), turnId = (string?)null, agentId = (string?)null, previewId = (string?)null,
        kind = "ask_human", files = Array.Empty<string>(), estUsd = (string?)null, detail = "Stalled", rule = "Needs you"
    });

    private static string Progress(LedgerService ledger, string run) => JsonSerializer.Serialize(ledger.Read(run).Progress);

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
            store.Append("r", 0, Owner("c", "run.created", new { crewId = "crew", crewSnapshotHash = "h", goal = "g", workspace = "w" }),
                Owner("s", "run.state_changed", new { from = "planned", to = "running", reason = "start" }));
            var ledger = new LedgerService(store);
            ledger.SetGoal("r", "Ship the report");
            ledger.AddFact("r", "Data is in sales.csv");
            ledger.SetPlan("r", [new("collect", "Collect data"), new("write", "Write report")]);
            ledger.ApplyUpdate("r", "plan", "append", "{\"id\":\"verify\",\"text\":\"Trace source\",\"owner\":\"analyst\"}");
            LedgerExpect(new LedgerService(new SqliteEventStore(db)).Read("r").Plan.Last().Owner == "analyst" &&
                ledger.Brief("r", "continue").Contains("owner: analyst"), "plan owner survives reopen and reaches the lead");
            LedgerThrows(() => ledger.ApplyUpdate("r", "plan", "append", "{\"id\":\"bad\",\"text\":\"Check\",\"owner\":\" \"}"), "invalid owner id");
            ledger.ApplyUpdate("r", "plan", "remove", "verify");
            ledger.AddDecision("r", "Use CSV");
            ledger.SetStep("r", "collect", StepStatus.Done);
            ledger.SetStep("r", "write", StepStatus.Working);
            ledger.SetStep("r", "collect", StepStatus.Blocked);
            LedgerExpect(ledger.Read("r").Progress.Steps.Select(x => x.Id + ":" + x.Status).SequenceEqual(["collect:Blocked", "write:Working"]),
                "updating a step keeps its position");
            ledger.SetNextSpeaker("r", "analyst");

            // One validated contract: plain text and unknown ids never reach the progress section.
            var kept = Progress(ledger, "r");
            foreach (var bad in new[] { "just some text", "{\"stepId\":\"ghost\",\"status\":\"done\"}", "{\"stepId\":\"write\",\"status\":\"finished\"}",
                "{\"stallCount\":0}", "[]", "" })
                LedgerThrows(() => ledger.ApplyUpdate("r", "progress", "set", bad), "progress rejects " + bad);
            LedgerThrows(() => ledger.ApplyUpdate("r", "progress", "append", "{\"stepId\":\"write\",\"status\":\"done\"}"), "progress only sets");
            LedgerThrows(() => ledger.ApplyUpdate("r", "plan", "append", "plain"), "plan items are structured");
            LedgerThrows(() => ledger.ApplyUpdate("r", "nonsense", "set", "x"), "unknown section");
            LedgerThrows(() => ledger.ApplyUpdate("r", "facts", "set", "x"), "facts do not take set");
            LedgerExpect(Progress(ledger, "r") == kept, "rejected updates leave the ledger untouched");
            var applied = ledger.ApplyUpdate("r", "progress", "set", "{\"stepId\":\"write\",\"status\":\"done\"}");
            LedgerExpect(applied.Progress.Steps.Single(x => x.Id == "write").Status == StepStatus.Done && applied.Progress.NextSpeaker == "analyst",
                "valid update merges into the typed progress record");
            ledger.ApplyUpdate("r", "plan", "append", "{\"id\":\"review\",\"text\":\"Review\"}");
            ledger.ApplyUpdate("r", "plan", "remove", "review");
            LedgerExpect(ledger.Read("r").Plan.Select(x => x.Id).SequenceEqual(["collect", "write"]), "plan items append and remove by id");

            // A raw text row written around the service (old data) is ignored, never parsed as the record.
            var seq = store.LastSequence("r");
            store.Append("r", seq, Owner("raw", "rolecrew.ledger.updated", new { section = "progress", op = "append", value = "garbage text" }));
            LedgerExpect(ledger.Read("r").Progress.Steps.Count == 2, "read skips a plain-text progress row");
            LedgerExpect(ledger.RecordRound("r", false) == StallAction.None && ledger.Read("r").Progress.StallCount == 1,
                "stall counting works after a plain-text progress row");

            // A raw set wipes the section instead; reads fall back to an empty record and stalls count from there.
            store.Append("q", 0, Owner("qc", "run.created", new { crewId = "crew", crewSnapshotHash = "h", goal = "g", workspace = "w" }));
            store.Append("q", 1, Owner("qraw", "rolecrew.ledger.updated", new { section = "progress", op = "set", value = "garbage text" }));
            LedgerExpect(ledger.Read("q").Progress.StallCount == 0 && ledger.RecordRound("q", false) == StallAction.None &&
                ledger.Read("q").Progress.StallCount == 1, "a raw progress set cannot break reads or stall counting");

            ledger.RecordRound("r", true);
            LedgerExpect(ledger.Read("r").Progress.StallCount == 0, "progress resets stalls");
            ledger.RecordRound("r", false); ledger.RecordRound("r", false);
            LedgerExpect(ledger.RecordRound("r", false) == StallAction.Replan, "third stall re-plans first");
            LedgerExpect(ledger.Read("r").Progress.StallCount == 0 && ledger.Read("r").Decisions.Any(d => d.Contains("re-plan")),
                "replan resets count and records decision");
            ledger.RecordRound("r", false); ledger.RecordRound("r", false);
            var before = Progress(ledger, "r");
            LedgerThrows(() => ledger.RecordRound("r", false), "AskHuman without a route is refused");
            LedgerExpect(Progress(ledger, "r") == before, "refused escalation leaves the ledger untouched");
            LedgerExpect(ledger.RecordRound("r", false, OwnerQuestion) == StallAction.AskHuman &&
                store.PendingApprovals("r").Count == 1 && store.Snapshot("r").State == "awaiting_approval", "ask_human uses the approval journal");
            LedgerExpect(ledger.Read("r").Progress.StallCount == 0 && ledger.Read("r").Progress.Replans == 0, "answered cycle starts over");
            ledger.RecordRound("r", false); ledger.RecordRound("r", false); ledger.RecordRound("r", false);
            ledger.RecordRound("r", false); ledger.RecordRound("r", false);
            var stalled = Progress(ledger, "r");
            LedgerThrows(() => ledger.RecordRound("r", false, OwnerQuestion), "escalation while an approval is pending is refused");
            LedgerExpect(Progress(ledger, "r") == stalled && store.PendingApprovals("r").Count == 1, "failed escalation keeps the stall count and adds no second approval");
            LedgerExpect(store.Read("r").Count(e => e.Data.Type == "rolecrew.ledger.updated") >= 8, "writes LedgerUpdated events");

            // Restart: a new store and service rebuild identical state from the journal.
            var reopened = new SqliteEventStore(db);
            var restored = new LedgerService(reopened).Read("r");
            LedgerExpect(restored.Goal == "Ship the report" && restored.Facts.Single() == "Data is in sales.csv" &&
                restored.Plan.Select(x => x.Id).SequenceEqual(["collect", "write"]) && restored.Progress.NextSpeaker == "analyst" &&
                restored.Progress.Steps.Select(x => x.Id + ":" + x.Status).SequenceEqual(["collect:Blocked", "write:Done"]), "ledger survives restart");
            reopened.Rebuild();
            LedgerExpect(JsonSerializer.Serialize(new LedgerService(reopened).Read("r")) == JsonSerializer.Serialize(restored), "ledger identical after projection replay");
            LedgerExpect(new LedgerService(reopened).RecordRound("r", true) == StallAction.None, "service keeps working after restart");
            Console.WriteLine("PASS ledger service");
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    private static void LedgerThrows(Action work, string name)
    {
        try { work(); }
        catch (Exception e) when (e is InvalidOperationException or LedgerValidationException) { return; }
        throw new Exception("Ledger check failed: " + name);
    }

    private static void LedgerExpect(bool ok, string name) { if (!ok) throw new Exception("Ledger check failed: " + name); }
}
