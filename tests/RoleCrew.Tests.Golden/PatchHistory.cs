using System.Runtime.CompilerServices;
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
        yield return patch with { State = "applied" };
        yield return new TurnEnded(StopReason.Completed);
    }
    public Task RespondAsync(string id, ApprovalDecision decision, CancellationToken ct) => throw new NotSupportedException();
    public Task CancelAsync(CancellationToken ct) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
