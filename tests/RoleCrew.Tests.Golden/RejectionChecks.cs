using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Runtimes.Fake;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private static async Task RejectionChecks()
    {
        await RejectProposals(withNotes: true, batch: true);
        await RejectProposals(withNotes: false);
        await DeniedPermission("kind: write, detail: Save cart, paths: [cart.py]", "You rejected the edit to cart.py, so the run stopped.");
        await RejectProposals(withNotes: true);
        await DeniedPermission("kind: command, detail: dotnet test", "You rejected the command “dotnet test”, so the run stopped.");
        await DeniedPermission("""kind: command, detail: '{"command":"npm test","threadId":"private"}'""",
            "You rejected the command “npm test”, so the run stopped.");
        Console.WriteLine("PASS rejection notes, redaction, repeat revisions, fresh write consent and denied runtime endings");
    }

    private static async Task RejectProposals(bool withNotes, bool batch = false)
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-reject-").FullName;
        try
        {
            var repo = MakeRepository(Path.Combine(folder, "work"), ("cart.py", "original\n"));
            var agents = new AgentLibrary(folder, folder);
            foreach (var id in new[] { "lead", "reviewer" })
                agents.Save(id, $"---\nname: {id}\ndescription: Member\nmodel: local-{id}\n---\nWork.", default);
            var crews = new CrewLibrary(folder, folder);
            var mode = batch ? "delegation" : "huddle\nspeakerSelection: round-robin";
            crews.Save("cart", "name: cart\nmode: " + mode + "\nmain: { agent: lead, access: write }\nsubagents: [{ agent: reviewer, access: read }]\n", default);
            using var provider = new WriterOllama("cart.py", "rejected\n") { AskForReview = batch };
            int sequence = 0;
            const string saved = "test-vault-value", typed = "sk-" + "1234567890abcdefghij";
            using var runs = new RunService(folder, model => new ModelRuntime(new(model.Provider, model.Model),
                _ => throw new Exception("Unexpected key."), provider), text => text.Replace(saved, "[REDACTED]"),
                clock: new FixtureClock(), nextId: () => $"revise-{Interlocked.Increment(ref sequence)}");
            var journal = new SqliteEventStore(Path.Combine(folder, "events.db"));
            var run = runs.Start("ollama:default", repo, "Fix the cart.", 32000, 0, crews, "cart").RunId;
            const string note = "  Keep the API.\nOnly change the return line in apply_discount.  ";
            const string fallback = "The owner declined this change. Do not retry it unless asked.";
            var approvals = new HashSet<string>();
            var branch = $"rolecrew/{run}/lead";
            for (int i = 0; i < 3; i++)
            {
                var preview = runs.Preview(run);
                runs.Approve(preview.PreviewId, preview.ConsentScope);
                var write = await NextRuntimeApproval(runs, run);
                var id = write.GetProperty("approvalId").GetString()!;
                Expect(write.GetProperty("kind").GetString() == "write" && approvals.Add(id), "Every revision needs fresh write consent.");
                var root = journal.Read(run).Single(e => e.Data.Type == "rolecrew.workspace.lease_granted").Data.Payload.GetProperty("worktreePath").GetString()!;
                Expect(File.ReadAllText(Path.Combine(root, "cart.py")).Trim() == "original" &&
                    GitOut(repo, "rev-parse", branch) == GitOut(repo, "rev-parse", "HEAD"), "An unapproved version reached disk.");
                if (i > 0) Expect(provider.Packets[i].Contains(i == 1 ? note : "Remove [REDACTED] and [REDACTED]."),
                    "The writer did not receive the owner's exact scrubbed words.");
                string? reason = !withNotes || i == 2 ? null : i == 0 ? note : $"Remove {saved} and {typed}.";
                runs.Decide(id, i == 2 ? "approve" : "reject", reason, null, null);
                await runs.WaitAsync(run).WaitAsync(Patience);
                if (batch)
                {
                    Expect(provider.Tools.Contains("request_review") && runs.PendingApprovals(run).Single().GetProperty("kind").GetString() == "every_step" &&
                        !journal.Read(run).Any(e => e.Data.Type == "tool.started" && e.Data.Payload.GetProperty("name").GetString() == "request_review"),
                        "The queued review overtook the rejection.");
                    Expect(runs.Preview(run).Request.Packet.Contains(note), "A later call in the batch swallowed the rejection note.");
                    return;
                }
                var packet = runs.Preview(run).Request.Packet;
                if (!withNotes)
                {
                    Expect(packet.EndsWith(fallback, StringComparison.Ordinal), "A rejection without a note changed the old instruction.");
                    return;
                }
                if (i == 2) break;
                var expected = i == 0 ? note : "Remove [REDACTED] and [REDACTED].";
                Expect(packet.Contains("propose_write returned\n") && packet.Contains(expected) && !packet.Contains(fallback),
                    "The rejection note was lost from the next tool result.");
                Expect(journal.Snapshot(run).Approvals.Single(a => a.ApprovalId == id).Note == expected,
                    "The saved note differed from the scrubbed tool result.");
                Expect(!journal.Read(run).Any(e => e.Data.Payload.GetRawText().Contains(saved) || e.Data.Payload.GetRawText().Contains(typed)) &&
                    !packet.Contains(saved) && !packet.Contains(typed), "The note leaked a credential.");
                provider.Content = i == 0 ? "another rejected draft\n" : "final\n";
            }
            Expect(GitOut(repo, "show", branch + ":cart.py").Trim() == "final" &&
                GitOut(repo, "rev-list", "--count", "HEAD.." + branch).Trim() == "1", "Only the approved version should be committed.");
            var events = journal.Read(run);
            Expect(events.Count(e => e.Data.Type == "rolecrew.huddle.speaker_selected") == 1 &&
                events.Count(e => e.Data.Type == "rolecrew.huddle.continued") == 3, "Rejections must stay in the writer's speaking turn.");
        }
        finally { DeleteTree(folder); }
    }

    private static async Task DeniedPermission(string request, string expected)
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-denied-").FullName;
        try
        {
            var script = "turns:\n- - permission: {" + request + "}\n  - text: Should not run\n";
            var clock = new FixtureClock();
            int sequence = 0;
            string NextId() => $"denied-{Interlocked.Increment(ref sequence)}";
            using var runs = new RunService(folder, _ => new FakeRuntime(new Dictionary<string, string> { ["assistant"] = script },
                clock, NextId), clock: clock, nextId: NextId);
            var run = runs.Start("ollama:local", "repo", "Check cart.", 32000, 0).RunId;
            var preview = runs.Preview(run);
            runs.Approve(preview.PreviewId, preview.ConsentScope);
            var ask = await NextRuntimeApproval(runs, run);
            runs.Decide(ask.GetProperty("approvalId").GetString()!, "reject", "Leave it alone.", null, null);
            await runs.WaitAsync(run).WaitAsync(Patience);
            var view = runs.Get(run);
            Expect(view.State == "cancelled" && view.EndDetail == expected, $"Wrong denied ending: {view.EndDetail}");
        }
        finally { DeleteTree(folder); }
    }
}
