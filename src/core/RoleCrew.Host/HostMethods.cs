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
    public override Task<Empty> ApprovalsDecideAsync(DecideApproval p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (p.Decision == ApprovalDecision.Approve) runs.Approve(p.ApprovalId, p.Note ?? "");
        else if (p.Decision == ApprovalDecision.Reject) runs.Reject(p.ApprovalId);
        else throw new NotSupportedException("Editing a dispatch requires a fresh preview.");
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
