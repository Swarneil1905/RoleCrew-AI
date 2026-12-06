using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Host;
using RoleCrew.Protocol;
using RoleCrew.EventStore;
using RoleCrew.Runtimes.Fake;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    // Production entry points: runs.start, the lead's turn loop, approvals.decide, and a host restart in between.
    private static async Task LedgerRunChecks()
    {
        foreach (var decision in new[] { "approve", "reject" })
        {
            var root = Path.Combine(Path.GetTempPath(), "rolecrew-ledger-run-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            RunService? engine = null;
            try
            {
                (RunService Engine, HostMethods Host) Open()
                {
                    var service = new RunService(root, _ => new FakeRuntime(new Dictionary<string, string> { ["assistant"] = "turns: [[{text: Working}]]" },
                        TimeProvider.System, () => Guid.NewGuid().ToString("N")));
                    return (service, new HostMethods(new CancellationTokenSource(), new ProfileCredentials(root), service));
                }
                var (first, host) = Open();
                engine = first;
                var started = await host.RunsStartAsync(new() { CrewId = "ollama:auto", WorkspaceId = "repo", Goal = "Ship it",
                    Budget = new() { MaxTokens = 10_000_000, MaxUsd = "0" } }, default);
                var run = started.RunId;
                LedgerExpect(engine.Ledger.Read(run).Goal == "Ship it", "initial run goal is available to the lead");
                engine.Ledger.SetPlan(run, [new("a", "Step a"), new("b", "Step b")]);
                var preview = engine.Preview(run);
                engine.Approve(preview.PreviewId, preview.ConsentScope);

                // The fake lead never advances the plan: three stalls re-plan, three more ask the owner.
                var ask = await WaitForOwnerQuestion(engine, run);
                var state = engine.Ledger.Read(run);
                LedgerExpect(ask.GetProperty("kind").GetString() == "ask_human" && engine.Get(run).State == "awaiting_approval", "stalled run asks the owner");
                LedgerExpect(state.Decisions.Count(d => d.Contains("re-plan before")) == 1 && state.Progress.StallCount == 0, "re-planned once before asking");

                // Restart: a new service over the same profile still routes the answer.
                engine.Dispose();
                (engine, host) = Open();
                var pending = (await host.ApprovalsListAsync(new() { RunId = run }, default)).Approvals.Single();
                LedgerExpect(pending.Kind == ApprovalKind.AskHuman, "pending question survives restart");
                if (decision == "approve")
                {
                    engine.Ledger.SetStep(run, "a", StepStatus.Done);
                    LedgerExpect((await host.RunsGetAsync(new() { RunId = run }, default)).StepLabel == "1 of 2",
                        "the summary shows progress on the current ledger plan");
                    engine.Ledger.SetStep(run, "b", StepStatus.Done); // The owner's answer unblocks the lead; it finishes the plan.
                    await host.ApprovalsDecideAsync(new() { ApprovalId = pending.ApprovalId, Decision = ApprovalDecision.Approve, Note = "Skip the flaky step" }, default);
                    var followUp = engine.Preview(run);
                    LedgerExpect(engine.Get(run).State == "awaiting_approval" && followUp.Request.Packet.Contains("Skip the flaky step"), "answer is previewed for consent before dispatch");
                    engine.Approve(followUp.PreviewId, followUp.ConsentScope);
                    await WaitForState(engine, run, "completed");
                    LedgerExpect(new SqliteEventStore(Path.Combine(root, "events.db")).Read(run).Any(e => e.Data.Type == "message.user_posted" &&
                        e.Data.Payload.GetProperty("text").GetString() == "Skip the flaky step"), "owner answer is recorded in the thread");
                }
                else
                {
                    await host.ApprovalsDecideAsync(new() { ApprovalId = pending.ApprovalId, Decision = ApprovalDecision.Reject, Note = "Stop here" }, default);
                    await WaitForState(engine, run, "cancelled");
                    LedgerExpect(engine.Get(run).EndReason == "stalled", "stopping after a stall ends the run as stalled");
                    LedgerExpect(engine.Get(run).EndDetail == "The crew stopped making progress, and you stopped the run.", "a stalled run says it stalled");
                }
                LedgerExpect(engine.Ledger.Read(run).Progress.StallCount == 0, decision + ": stall count reset after the owner answers");
                try { await host.ApprovalsDecideAsync(new() { ApprovalId = pending.ApprovalId, Decision = ApprovalDecision.Approve }, default); LedgerExpect(false, "second answer"); }
                catch (InvalidOperationException) { }
            }
            finally { engine?.Dispose(); try { Directory.Delete(root, true); } catch (IOException) { } }
        }
        Console.WriteLine("PASS lead stall rounds re-plan, ask the owner, and resume or stop across restart");
    }

    private static async Task<JsonElement> WaitForOwnerQuestion(RunService engine, string run)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (true)
        {
            var row = engine.PendingApprovals(run).FirstOrDefault(x => x.TryGetProperty("kind", out var k) && k.GetString() == "ask_human");
            if (row.ValueKind != JsonValueKind.Undefined) return row;
            foreach (var request in engine.PendingApprovals(run))
            {
                if (!request.TryGetProperty("savableRuleId", out _)) continue;
                var preview = engine.Preview(request.GetProperty("previewId").GetString()!);
                LedgerExpect(preview.Request.Packet.Contains("Step a"), "follow-up previews include the current ledger plan");
                engine.Approve(preview.PreviewId, preview.ConsentScope);
            }
            await Task.Delay(20, limit.Token);
        }
    }

    private static async Task WaitForState(RunService engine, string run, string want)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (engine.Get(run).State != want) await Task.Delay(20, limit.Token);
    }
}
