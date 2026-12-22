using RoleCrew.EventStore;

namespace RoleCrew.Engine;

public sealed record RunAgentView(string AgentId, string Name, string Runtime, string Kind, string State, bool Writes, string? Model = null);
public sealed record RunView(string RunId, string CrewId, string Goal, string State, long LastSeq, string CrewName,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string? SpentUsd, string? BudgetUsd, string StepLabel,
    int PendingApprovals, string? WorktreeBranch, IReadOnlyList<RunAgentView> Agents, string? EndReason = null, string? EndDetail = null,
    string? Workspace = null, string? CrewFile = null, int? MaxRounds = null, long? MaxTokens = null)
{
    public int AppliedChanges { get; init; }
    public string[] AppliedBranches { get; init; } = [];
    public bool PlainFolder { get; init; }
    public string? ReplyIssue { get; init; }
}

public sealed partial class RunService
{
    private static RunView View(RunSummaryRecord r) => new(r.RunId, r.CrewId, r.Goal, r.State, r.LastSeq, r.CrewName,
        r.CreatedAt, r.UpdatedAt, r.SpentUsd, r.BudgetUsd, LedgerService.StepLabel(r), r.PendingApprovals, r.WorktreeBranch,
        r.Agents.Select(a => new RunAgentView(a.AgentId, a.Name, a.Runtime, a.Kind, a.State, a.Writes, a.Model)).ToArray(), r.EndReason, r.EndDetail, r.Workspace, r.CrewFile, r.MaxRounds, r.MaxTokens)
    {
        AppliedChanges = r.AppliedChanges.Count, PlainFolder = r.PlainFolder,
        ReplyIssue = r.ReplyIssue,
        AppliedBranches = r.PlainFolder ? [] : r.AppliedChanges.Select(c => c.Branch).OfType<string>().Distinct().ToArray()
    };
}
