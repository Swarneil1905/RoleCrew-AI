using System.Text.Json;
using RoleCrew.EventStore;

internal static partial class Program
{
    private static void SummaryChecks()
    {
        using var temp = new TemporaryFolder();
        var store = Open(temp.Path);
        var created = Event("c", "run.created", new {
            crewId = "crew:night", crewSnapshotHash = "h", goal = "Inspect", workspace = "repo",
            crewFile = "night", budgetUsd = "4.50", speakerSelection = "round-robin",
            lead = new { agentId = "analyst", model = "local", writes = true },
            workers = new[] { new { agentId = "reviewer", model = "local", writes = false } }
        });
        store.Append(Run, 0, created, Creation()[1]);
        var lease = store.Acquire(Run, "one", "analyst", "preview", TimeSpan.FromMinutes(5), AttemptEffect.ReadOnly);
        var summary = store.RunSummary(Run);
        Check(summary.CrewName == "night" && summary.CreatedAt == Start && summary.BudgetUsd == "4.50" &&
            summary.SpentUsd == null && summary.Agents.Count == 2 && summary.Agents[0].Writes &&
            summary.Agents[0].State == "running" && summary.Agents[1].State == "idle", "summary from roster and active turn");
        EventData Cost(string id, string? usd) => Event(id, "rolecrew.usage.recorded", new {
            turnId = "one", tokensIn = 1, tokensOut = 2, usd, priceStatus = usd == null ? "unknown" : "known"
        }, Agent);
        store.AppendTurn(lease, store.LastSequence(Run), Cost("paid", "0.000000001"), Cost("paid2", "0.000000002"));
        Check(store.RunSummary(Run).SpentUsd == "0.000000003", "precise total for priced receipts");
        store.AppendTurn(lease, store.LastSequence(Run), Cost("unknown", null));
        store.Complete(lease);
        store.Append(Run, store.LastSequence(Run), Event("work", "rolecrew.workspace.lease_granted",
            new { worktreePath = "folder", branch = "feature/test", agentId = "analyst" }) with { At = Start.AddSeconds(7) });
        summary = store.RunSummary(Run);
        Check(summary.SpentUsd == null && summary.WorktreeBranch == "feature/test" && summary.UpdatedAt == Start.AddSeconds(7),
            "mixed receipts stay unpriced and only the branch is projected");
        var before = JsonSerializer.Serialize(summary);
        store.Rebuild();
        Check(JsonSerializer.Serialize(store.RunSummaries().Single()) == before, "rebuilt summary matches live projection");
    }
}
