using System.Globalization;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Protocol;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Host;

public sealed class HostMethods(CancellationTokenSource stop, ProfileCredentials credentials, RunService runs) : RpcServerStub
{
    private static RunSummary Summary(RunView run) => new() { RunId = run.RunId, CrewId = run.CrewId, Goal = run.Goal,
        State = JsonSerializer.Deserialize<RunState>(JsonSerializer.Serialize(run.State), ProtocolWire.Options), LastSeq = run.LastSeq };
    public override Task<RunSummary> RunsStartAsync(StartRun p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var maxUsd = p.Budget?.MaxUsd is { } value ? decimal.Parse(value, CultureInfo.InvariantCulture) : 0;
        return Task.FromResult(Summary(runs.Start(p.CrewId, p.WorkspaceId, p.Goal, p.Budget?.MaxTokens ?? 16000, maxUsd)));
    }
    public override async Task<RunSummary> RunsPauseAsync(RunKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Summary(await runs.PauseAsync(p.RunId));
    }
    public override async Task<RunSummary> RunsStopAsync(RunKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Summary(await runs.StopAsync(p.RunId));
    }
    public override Task<RunSummary> RunsResumeAsync(RunKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Summary(runs.Resume(p.RunId)));
    }
    public override Task<RunSummary> RunsGetAsync(RunKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Summary(runs.Get(p.RunId)));
    }
    public override Task<RunList> RunsListAsync(Empty p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new RunList { Runs = runs.List().Select(Summary).ToArray() });
    }
    public override Task<DispatchPreviewed> PreviewGetAsync(PreviewKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(runs.PreviewJson(p.PreviewId).Deserialize<DispatchPreviewed>(ProtocolWire.Options)!);
    }
    private static string? Field(JsonElement row, string name) =>
        row.TryGetProperty(name, out var field) ? field.GetString() : null;
    public override Task<ApprovalList> ApprovalsListAsync(RunKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var approvals = runs.PendingApprovals(p.RunId).Select(row => new PendingApproval {
            RunId = p.RunId, ApprovalId = row.GetProperty("approvalId").GetString()!,
            TurnId = Field(row, "turnId"), AgentId = Field(row, "agentId"), PreviewId = Field(row, "previewId"),
            Kind = row.GetProperty("kind").Deserialize<ApprovalKind>(ProtocolWire.Options),
            Detail = row.GetProperty("detail").GetString()!, Rule = Field(row, "rule"), EstUsd = Field(row, "estUsd"),
            Files = row.TryGetProperty("files", out var files) ? files.Deserialize<string[]>() : null,
            SavableRuleId = Field(row, "savableRuleId")
        }).ToArray();
        return Task.FromResult(new ApprovalList { Approvals = approvals });
    }
    public override Task<Empty> ApprovalsDecideAsync(DecideApproval p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        runs.Decide(p.ApprovalId, p.Decision.ToString().ToLowerInvariant(), p.Note, p.ConsentScope, p.AlwaysAllowRuleId);
        return Task.FromResult(new Empty());
    }
    public override Task<Empty> ConnectionsSetKeyAsync(SetConnectionKey p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        credentials.Write(p.ConnectionId, p.Key);
        return Task.FromResult(new Empty());
    }
    public override Task<Empty> SystemShutdownAsync(Empty p, CancellationToken ct)
    {
        stop.CancelAfter(100);
        return Task.FromResult(new Empty());
    }
}
