using System.Text.Json;
using RoleCrew.EventStore;

internal static partial class Program
{
    private static void SummaryChecks()
    {
        CheckAppliedFiles();
        CheckUnpricedAttempts();
        CheckLegacyInbox();
        CheckModelsAndInterruptedTurns();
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
        var second = store.Acquire(Run, "two", "reviewer", "p2", TimeSpan.FromMinutes(1), AttemptEffect.ReadOnly);
        store.Complete(second);
        var third = store.Acquire(Run, "three", "analyst", "p3", TimeSpan.FromMinutes(1), AttemptEffect.ReadOnly);
        Check(store.RunSummary(Run).Round == 2, "third huddle turn starts round two");
        store.TryFailReadOnly(third, "failed");
        store.Transition(Run, "running", "failed", "turn failed");
        summary = store.RunSummary(Run);
        Check(summary.Round == 2, "failed third turn stays in round two");
        var before = JsonSerializer.Serialize(summary);
        store.Rebuild();
        Check(JsonSerializer.Serialize(store.RunSummaries().Single()) == before, "rebuilt summary matches live projection");
    }

    private static void CheckAppliedFiles()
    {
        using var temp = new TemporaryFolder();
        var store = Open(temp.Path);
        store.Append(Run, 0, Creation());
        const string branch = "rolecrew/sales/analyst";
        store.Append(Run, store.LastSequence(Run), Event("writer", "rolecrew.workspace.lease_granted",
            new { worktreePath = "folder", branch, agentId = "analyst" }));
        var lease = store.Acquire(Run, "turn", "analyst", "preview", TimeSpan.FromMinutes(5), AttemptEffect.MayWrite);
        EventData Change(string id, string path, string state) => Event(id, "rolecrew.workspace.diff_updated",
            new { proposalId = "turn/item", state, added = 1, removed = 0, files = new[] { new { path, added = 1, removed = 0 } } }, Agent);
        store.AppendTurn(lease, store.LastSequence(Run), Change("first", "a", "proposed"), Change("second", "a", "applied"),
            Change("third", "b", "applied"), Change("fourth", "c", "rejected"));
        store.Complete(lease);
        store.Transition(Run, "running", "failed", "The turn failed.", "failed");
        Check(store.RunSummary(Run).AppliedChanges.SequenceEqual([new AppliedChange("a", branch), new AppliedChange("b", branch)]),
            "one proposal can report separate states for each file");
    }

    private static void CheckUnpricedAttempts()
    {
        foreach (var outcome in new[] { "running", "failed", "cancelled", "retry" })
        {
            using var temp = new TemporaryFolder();
            var store = Open(temp.Path);
            store.Append(Run, 0, Creation());
            var first = store.Acquire(Run, "one", "analyst", "p", TimeSpan.FromMinutes(1), AttemptEffect.ReadOnly);
            store.AppendTurn(first, store.LastSequence(Run), Event("cost", "rolecrew.usage.recorded",
                new { turnId = "one", tokensIn = 1, tokensOut = 2, usd = "0.25", priceStatus = "known" }, Agent));
            if (outcome == "retry")
            {
                store.RecoverAfterTakingOwnership();
                store.Resume(Run, "owner");
                store.Acquire(Run, "one", "analyst", "p", TimeSpan.FromMinutes(1), AttemptEffect.ReadOnly);
            }
            else
            {
                store.Complete(first);
                var second = store.Acquire(Run, "two", "analyst", "q", TimeSpan.FromMinutes(1), AttemptEffect.ReadOnly);
                if (outcome != "running") store.TryFailReadOnly(second, "failed", outcome == "cancelled");
            }
            Check(store.RunSummary(Run).SpentUsd == null, $"missing receipt on {outcome} attempt keeps spend unknown");
        }
    }

    // Two agents on one provider keep their own assigned models; an agent outside the roster shows its latest dispatch model.
    // A write turn interrupted by a restart stays "uncertain" until the owner reconciles it.
    private static void CheckModelsAndInterruptedTurns()
    {
        using var temp = new TemporaryFolder();
        var store = Open(temp.Path);
        store.Append(Run, 0, Event("c", "run.created", new {
            crewId = "crew:pair", crewSnapshotHash = "h", goal = "Inspect", workspace = "repo", budgetUsd = "1",
            lead = new { agentId = "analyst", model = "llama3.2:3b", writes = true },
            workers = new[] { new { agentId = "reviewer", model = "qwen2.5:7b", writes = false } }
        }), Creation()[1]);
        store.Append(Run, store.LastSequence(Run), Event("preview", "rolecrew.dispatch.previewed", new { previewId = "p", agentId = "scribe",
            provider = "ollama", model = "phi4:14b", packetHash = "h", estTokensIn = 1, estTokensOut = 2, estUsd = "0", consent = "review", rule = (string?)null }));
        store.Acquire(Run, "write", "analyst", "p", TimeSpan.FromHours(1), AttemptEffect.MayWrite);
        store.RecoverAfterTakingOwnership();
        var summary = store.RunSummary(Run);
        var agents = summary.Agents.ToDictionary(a => a.AgentId);
        Check(agents["analyst"].Model == "llama3.2:3b" && agents["reviewer"].Model == "qwen2.5:7b" && agents["scribe"].Model == "phi4:14b" &&
            agents.Values.All(a => a.Runtime == "ollama"), "each agent keeps its own model on a shared provider");
        Check(summary.State == "needs_reconciliation" && agents["analyst"].State == "uncertain",
            "an interrupted write turn reads as awaiting reconciliation, not idle");
    }

    private static void CheckLegacyInbox()
    {
        using var temp = new TemporaryFolder();
        var store = Open(temp.Path);
        store.Append(Run, 0, Creation()[0],
            Event("preview", "rolecrew.dispatch.previewed", new { previewId = "p", agentId = "reviewer",
                provider = "ollama", model = "m", packetHash = "h", estTokensIn = 1, estTokensOut = 2,
                estUsd = "0", consent = "review", rule = (string?)null }),
            Event("wait", "run.state_changed", new { from = "planned", to = "awaiting_approval", reason = "review" }));
        var summary = store.RunSummary(Run);
        Check(summary.PendingApprovals == 1 && summary.Agents.Single().State == "awaiting_approval",
            "legacy preview-only approval belongs to its waiting agent");
        Refuses(() => store.PendingInbox("missing"));
    }
}
