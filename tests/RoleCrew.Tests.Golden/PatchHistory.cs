using System.Runtime.CompilerServices;
using System.Text.Json;
using RoleCrew.Domain;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Runtimes;

namespace RoleCrew.Tests.Golden;

internal sealed class PatchHistory : IAgentRuntime, IAgentSession
{
    internal static async Task Verify()
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-patch-");
        try
        {
            using var engine = new RunService(folder.FullName, _ => new PatchHistory(), s => s.Replace("fixture-token", "[REDACTED]"));
            var run = engine.Start("ollama:test", "workspace", "Review the patch");
            var preview = engine.Preview(run.RunId);
            engine.Approve(preview.PreviewId, preview.ConsentScope);
            using (var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
            {
                JsonElement ask;
                while ((ask = engine.PendingApprovals(run.RunId).SingleOrDefault(r => r.GetProperty("kind").GetString() == "write")).ValueKind
                    == JsonValueKind.Undefined) await Task.Delay(10, limit.Token);
                var diff = new SqliteEventStore(Path.Combine(folder.FullName, "events.db")).Read(run.RunId, 0)
                    .Single(e => e.Data.Type == "rolecrew.workspace.diff_updated").Data.Payload;
                // The approval cites the recorded proposal, in the same turn namespace, so the UI can open that exact revision.
                if (ask.GetProperty("proposalId").GetString() is not { } cited || cited != diff.GetProperty("proposalId").GetString() ||
                    !cited.EndsWith("/edit-1", StringComparison.Ordinal))
                    throw new Exception("The write approval does not cite the proposal it asks about.");
                // The cross-run inbox carries the same citation, so Review opens the patch the approval asks about.
                using var stop = new CancellationTokenSource();
                var listed = (await new RoleCrew.Host.HostMethods(stop, new RoleCrew.Runtimes.Model.ProfileCredentials(folder.FullName), engine)
                    .ApprovalsListAsync(new(), default)).Approvals.Single(p => p.ApprovalId == ask.GetProperty("approvalId").GetString());
                if (listed.ProposalId != cited || listed.Seq is not > 0) throw new Exception("The inbox lost the approval's proposal or position.");
                engine.Decide(ask.GetProperty("approvalId").GetString()!, "approve", null, null, null);
            }
            await engine.WaitAsync(run.RunId);
            var store = new SqliteEventStore(Path.Combine(folder.FullName, "events.db"));
            var events = store.Read(run.RunId, 0).Where(e => e.Data.Type == "rolecrew.workspace.diff_updated").ToList();
            if (engine.Get(run.RunId).State != "completed" || events.Count != 2 ||
                events[0].Data.Payload.GetProperty("proposalId").GetString() != events[1].Data.Payload.GetProperty("proposalId").GetString() ||
                !events.Select(e => e.Data.Payload.GetProperty("state").GetString()).SequenceEqual(["proposed", "applied"]) ||
                events.Any(e => e.Data.Payload.GetProperty("files")[0].GetProperty("patch").GetString() != "@@ -0,0 +1 @@\n+[REDACTED]"))
                throw new Exception("Recorded patch history was lost or contained unredacted content.");
        }
        finally { folder.Delete(true); }
    }
    public RuntimeKind Kind => RuntimeKind.Fake;
    public Task<RuntimeProbe> ProbeAsync(CancellationToken ct) => Task.FromResult(new RuntimeProbe(true));
    public Task<IAgentSession> StartSessionAsync(SessionStart start, CancellationToken ct) => Task.FromResult<IAgentSession>(this);
    public async IAsyncEnumerable<RuntimeEvent> SendAsync(TurnInput input, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.Yield();
        var patch = new FilePatch("report.md", 1, 0, "proposed") { ProposalId = "edit-1", Patch = "@@ -0,0 +1 @@\n+fixture-token" };
        yield return patch;
        yield return new PermissionRequested("ask-1", PermissionKind.Write, "Write report.md", ["report.md"]) { ProposalId = "edit-1" };
        yield return patch with { State = "applied" };
        yield return new TurnEnded(StopReason.Completed);
    }
    public Task RespondAsync(string id, ApprovalDecision decision, CancellationToken ct) =>
        id == "ask-1" ? Task.CompletedTask : throw new NotSupportedException();
    public Task CancelAsync(CancellationToken ct) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
