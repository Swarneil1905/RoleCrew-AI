using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Host;
using RoleCrew.Protocol;
using RoleCrew.Runtimes.Fake;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private static async Task ApprovalChecks()
    {
        var folder = Path.Combine(Path.GetTempPath(), "rolecrew-approval-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            const string script = """
                turns:
                - - permission: {kind: write, detail: Save report, paths: [report.md]}
                  - tool: {name: write, args: '{"path":"report.md"}', result: '{"saved":true}'}
                  - text: Saved
                """;
            RunService Open() => new(folder, _ => new FakeRuntime(new Dictionary<string, string> { ["assistant"] = script },
                TimeProvider.System, () => Guid.NewGuid().ToString("N")));
            using var stop = new CancellationTokenSource();
            using var engine = Open();
            var host = new HostMethods(stop, new ProfileCredentials(folder), engine);
            var store = new SqliteEventStore(Path.Combine(folder, "events.db"));
            const string crew = "ollama:approval";
            Task<RunSummary> Start(string goal, string workspace = "repo") =>
                host.RunsStartAsync(new() { CrewId = crew, WorkspaceId = workspace, Goal = goal,
                    Budget = new() { MaxTokens = 200000, MaxUsd = "0" } }, default);
            var earlier = await Start("First inbox item");
            var later = await Start("Second inbox item");
            var inbox = (await host.ApprovalsListAsync(new(), default)).Approvals;
            // The Review inbox sorts and links by the request's journal position and time.
            if (inbox.Any(p => p.Seq is not > 0 || p.RequestedAt == null) || inbox[0].RequestedAt < inbox[1].RequestedAt)
                throw new Exception("Cross-run approvals lost their request position or newest-first order.");
            if (!inbox.Select(p => p.RunId).SequenceEqual([later.RunId, earlier.RunId]) ||
                later.PendingApprovals != 1 || later.BudgetUsd != "0" || later.SpentUsd != null)
                throw new Exception("The cross-run inbox or its summary lost the order, scope or unknown price.");
            await host.RunsStopAsync(new() { RunId = later.RunId }, default);
            await host.RunsStopAsync(new() { RunId = earlier.RunId }, default);
            if ((await host.ApprovalsListAsync(new(), default)).Approvals.Count != 0)
                throw new Exception("Stopped runs still appear in the inbox.");
            async Task<PendingApproval> Pending(string run, bool runtime = false)
            {
                using var limit = new CancellationTokenSource(Patience);
                while (true)
                {
                    var rows = (await host.ApprovalsListAsync(new() { RunId = run }, limit.Token)).Approvals;
                    var row = rows.SingleOrDefault(x => (x.TurnId != null) == runtime);
                    if (row != null) return row;
                    await Task.Delay(10, limit.Token);
                }
            }
            Task Decide(PendingApproval p, ApprovalDecision decision, string? note = null, string? scope = null, string? rule = null) =>
                host.ApprovalsDecideAsync(new() { ApprovalId = p.ApprovalId, Decision = decision, Note = note, ConsentScope = scope,
                    AlwaysAllowRuleId = rule }, default);
            static async Task MustFail(Func<Task> act)
            {
                try { await act(); }
                catch (InvalidOperationException) { return; }
                throw new Exception("Invalid approval decision was accepted.");
            }

            foreach (var mode in new[] { "everyCall", "cloudOnly", "never" })
            {
                var started = await host.RunsStartAsync(new() { CrewId = crew, WorkspaceId = "repo", Goal = mode,
                    ModelApproval = mode, Budget = new() { MaxTokens = 200000, MaxUsd = "0" } }, default);
                var manual = mode == "everyCall";
                var request = await Pending(started.RunId, !manual);
                if (request.Kind != (manual ? ApprovalKind.EveryStep : ApprovalKind.Write))
                    throw new Exception("Model approval changed the write gate.");
                var history = await host.ApprovalsListAsync(new() { RunId = started.RunId, DecidedOffset = 0 }, default);
                if (manual ? history.Approvals.Any() : history.Approvals.Single().Automatic != true)
                    throw new Exception("Model policy did not record the automatic decision.");
                await host.RunsStopAsync(new() { RunId = started.RunId }, default);
            }
            if (RoleCrew.Domain.ModelConsent.Allows("cloudOnly", "ollama", "http://localhost:11434", "gemma4:cloud") ||
                RoleCrew.Domain.ModelConsent.Allows("cloudOnly", "ollama", "http://10.0.0.1:11434", "test") ||
                RoleCrew.Domain.ModelConsent.Allows("cloudOnly", "openai", "https://api.openai.com", "test") ||
                RoleCrew.Domain.ModelConsent.Allows(null, "ollama", "http://localhost:11434", "test") ||
                !RoleCrew.Domain.ModelConsent.Allows("never", "openai", "https://api.openai.com", "test"))
                throw new Exception("Cloud, remote Ollama and legacy dispatch boundaries changed.");

            var run = (await Start("First draft")).RunId;
            var first = await Pending(run);
            await Decide(first, ApprovalDecision.Edit, "Send the revised packet");
            var revised = await Pending(run);
            var preview = engine.Preview(run);
            if (preview.Request.Packet != "Send the revised packet" || revised.ApprovalId == first.ApprovalId ||
                revised.AgentId != "assistant" || revised.Files?.Count != 0 || revised.EstUsd != "0" || revised.Rule == null)
                throw new Exception("Incomplete edited dispatch approval.");
            await MustFail(() => Decide(first, ApprovalDecision.Approve, scope: preview.ConsentScope));
            await MustFail(() => Decide(revised, ApprovalDecision.Approve, scope: preview.ConsentScope, rule: "foreign-rule"));
            await Decide(revised, ApprovalDecision.Approve, note: "Reviewed the revised packet", scope: preview.ConsentScope, rule: revised.SavableRuleId);
            var operation = await Pending(run, runtime: true);
            if (operation.PreviewId != preview.PreviewId || operation.Kind != ApprovalKind.Write ||
                operation.Files?.Single() != "report.md" || operation.EstUsd != null || operation.Rule == null)
                throw new Exception("Runtime request lacks its action, files, or associated packet.");
            await MustFail(() => Decide(operation, ApprovalDecision.Approve, rule: revised.SavableRuleId));
            await Decide(operation, ApprovalDecision.Approve);
            await engine.WaitAsync(run).WaitAsync(Patience);
            if (engine.Get(run).State != "completed" || store.Snapshot(run).Thread.Last().Text != "Saved" ||
                !store.Read(run).Any(x => x.Data.Type == "tool.completed"))
                throw new Exception("Explicit operation approval was not delivered to the runtime.");

            // Recreate the service to prove the grant comes from the journal. Only an identical
            // packet/destination/workspace may match; the runtime still asks about its own operation.
            using var restarted = Open();
            var repeated = restarted.Start(crew, "repo", "Send the revised packet", 200000);
            using var deadline = new CancellationTokenSource(Patience);
            while (!restarted.PendingApprovals(repeated.RunId).Any(x => x.TryGetProperty("turnId", out _)))
                await Task.Delay(10, deadline.Token);
            var pending = restarted.PendingApprovals(repeated.RunId).Single().GetProperty("approvalId").GetString()!;
            restarted.Decide(pending, "edit", "Do a read-only summary", null, null);
            await restarted.WaitAsync(repeated.RunId).WaitAsync(Patience);
            var edited = restarted.Preview(repeated.RunId);
            if (edited.Request.Packet != "Do a read-only summary" || restarted.Get(repeated.RunId).State != "awaiting_approval")
                throw new Exception("Runtime edit executed the old operation or skipped fresh approval.");
            restarted.Approve(edited.PreviewId, edited.ConsentScope);
            while (!restarted.PendingApprovals(repeated.RunId).Any(x => x.TryGetProperty("turnId", out _)))
                await Task.Delay(10, deadline.Token);
            var reject = restarted.PendingApprovals(repeated.RunId).Single().GetProperty("approvalId").GetString()!;
            restarted.Decide(reject, "reject", "Leave report.md untouched", null, null);
            await restarted.WaitAsync(repeated.RunId).WaitAsync(Patience);
            var snapshot = store.Snapshot(repeated.RunId);
            if (snapshot.State != "cancelled" || snapshot.Approvals.Last().Note != "Leave report.md untouched" ||
                store.Read(repeated.RunId).First(x => x.Data.Type == "rolecrew.approval.decided").Data.Actor.Kind != "system")
                throw new Exception("Replay lost the owner note or saved-rule decision.");

            var other = await Start("Send the revised packet", "other-repo");
            if (other.State != RunState.AwaitingApproval) throw new Exception("Saved rule crossed its workspace.");
            var left = await Pending(other.RunId);
            await Decide(left, ApprovalDecision.Reject, "Wrong workspace");
            if (store.Snapshot(other.RunId).Approvals.Single().Note != "Wrong workspace") throw new Exception("Dispatch rejection note lost.");
            store.Rebuild();
            if (store.Snapshot(run).Approvals.Single(x => x.ApprovalId == revised.ApprovalId).Note != "Reviewed the revised packet")
                throw new Exception("The dispatch approval lost the owner's note on replay.");
            if (store.Snapshot(repeated.RunId).Approvals.Last().Note != "Leave report.md untouched" ||
                !store.HasCrewRule(revised.SavableRuleId!)) throw new Exception("Approval projection rebuild disagrees with the journal.");
            Console.WriteLine("PASS replayable dispatch and runtime approvals, exact crew rules, edits and rejection notes");
        }
        finally { Directory.Delete(folder, true); }
    }
}
