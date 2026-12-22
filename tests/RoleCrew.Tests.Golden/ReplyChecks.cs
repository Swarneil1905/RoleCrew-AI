using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private sealed class ReplyProvider : HttpMessageHandler
    {
        public List<(string Model, string Packet)> Calls { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var root = body.RootElement;
            Calls.Add((root.GetProperty("model").GetString()!, root.GetProperty("messages")[0].GetProperty("content").GetString()!));
            var content = Calls.Count switch { 1 => "", 2 => "The partial draft", 3 => "The complete draft.", _ => "Reviewed.\nHuddle complete" };
            var wire = JsonSerializer.Serialize(new { done = true, done_reason = Calls.Count <= 2 ? "length" : "stop",
                message = new { content, thinking = "never publish this" }, prompt_eval_count = 8,
                eval_count = Calls.Count switch { 1 => 4096, 2 => (int?)null, _ => 12 } });
            return new(System.Net.HttpStatusCode.OK) { Content = new StringContent(wire + "\n") };
        }
    }

    private static async Task ReplyChecks()
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-reply-").FullName;
        using var provider = new ReplyProvider();
        RunService Open(TimeSpan? ttl = null) => new(folder, model => new ModelRuntime(new(model.Provider, model.Model, model.Endpoint, model.MaxOutputTokens),
            _ => throw new Exception("Local call"), provider), attemptTtl: ttl);
        var runs = Open();
        try
        {
            var agents = new AgentLibrary(folder, folder);
            foreach (var id in new[] { "writer", "critic" })
                agents.Save(id, $"---\nname: {id}\ndescription: Test\nmodel: local-{id}\n---\nWork.", default);
            var crews = new CrewLibrary(folder, folder);
            crews.Save("review", "name: review\nmode: huddle\nspeakerSelection: round-robin\nmain: {agent: writer, access: write}\nsubagents: [{agent: critic}]\n", default);
            var run = runs.Start("ollama:default", WorkspaceTools.TextOnly, "Write the reply.", 64000, 0, crews, "review").RunId;
            var store = new SqliteEventStore(Path.Combine(folder, "events.db"));
            var first = runs.Preview(run);
            async Task Approve()
            {
                var p = runs.Preview(run);
                runs.Approve(p.PreviewId, p.ConsentScope);
                await runs.WaitAsync(run).WaitAsync(Patience);
            }
            await Approve();
            Expect(provider.Calls.Count == 1 && runs.Get(run).State == "awaiting_approval" &&
                runs.Preview(run).Request.AgentId == "writer", "An empty reply must wait for its own retry.");
            Expect(runs.PendingApprovals(run).Single().GetProperty("replyIssue").GetString()!.Contains("writer sent no reply"),
                "The approval must name the writer.");
            Expect(runs.Preview(run).PreviewId != first.PreviewId && runs.Preview(run).PacketHash == first.PacketHash,
                "Retry needs fresh consent for the same packet.");
            Expect(runs.PendingApprovals(run).Single().GetProperty("savableRuleId").ValueKind == JsonValueKind.Null,
                "Retry is a one-time decision.");
            try { runs.Accept(run); throw new Exception("Accepted an empty reply."); } catch (InvalidOperationException) { }
            runs.Dispose();
            runs = Open();
            await Approve();
            Expect(runs.Get(run).ReplyIssue!.Contains("cut off") && provider.Calls.Count == 2, "A cut-off reply needs owner action.");
            Expect(runs.InspectSpans(run, default).Count(s => s.Attributes.GetValueOrDefault("gen_ai.response.finish_reasons") == "length") == 2 &&
                store.Read(run).Count(e => e.Data.Type == "rolecrew.usage.recorded") == 1, "Keep the reason without inventing missing token counts.");
            Expect(runs.InspectSpans(run, default).Any(s => s.Attributes.GetValueOrDefault("rolecrew.reply_issue")?.Contains("writer sent no reply") == true),
                "Trace should identify the affected agent.");
            await Approve();
            Expect(provider.Calls.Take(3).Distinct().Count() == 1 && runs.Preview(run).Request.AgentId == "critic" &&
                runs.Get(run).ReplyIssue == null, "Only a complete retry may advance.");
            await Approve();
            var history = store.Read(run);
            Expect(runs.Get(run).EndReason == "crew_finished" && provider.Calls.Count == 4 &&
                provider.Calls[3].Packet.Contains("The complete draft.") && !provider.Calls[3].Packet.Contains("partial draft"),
                "Only the successful retry belongs in the next packet.");
            Expect(history.Any(e => e.Data.Type == "message.delta" && e.Data.Payload.GetRawText().Contains("partial draft")) &&
                !history.Any(e => e.Data.Payload.GetRawText().Contains("never publish this")) &&
                history.Count(e => e.Data.Type == "rolecrew.huddle.speaker_selected") == 2, "Keep visible text, never hidden thinking or duplicate speaker changes.");
            provider.Calls.Clear();
            var automatic = runs.Start("ollama:default", WorkspaceTools.TextOnly, "Write again.", 64000, 0, crews, "review",
                new RunModels("ollama", "default", ModelApproval: "never")).RunId;
            await runs.WaitAsync(automatic).WaitAsync(Patience);
            Expect(provider.Calls.Count == 1 && runs.Get(automatic).ReplyIssue != null, "Even automatic model calls must wait before retry.");
            await ExpectRefusalAsync(() => runs.PauseAsync(automatic), "Pause and resume must not bypass the retry decision.");
            await runs.StopAsync(automatic);
            Expect(runs.Get(automatic).State == "cancelled" && provider.Calls.Count == 1, "Stopping instead of retrying must send nothing.");
            provider.Calls.Clear();
            var small = runs.Start("ollama:default", WorkspaceTools.TextOnly, "Short draft.", 8000, 0, crews, "review").RunId;
            var request = runs.Preview(small);
            runs.Approve(request.PreviewId, request.ConsentScope);
            var budget = await NextRuntimeApproval(runs, small);
            Expect(budget.GetProperty("kind").GetString() == "budget" && runs.Get(small).ReplyIssue != null,
                "Show the reply failure even before the budget decision.");
            await runs.StopAsync(small);
            Expect(runs.InspectSpans(small, default).Any(s => s.Attributes.ContainsKey("rolecrew.reply_issue")),
                "Stopping at the budget checkpoint must preserve the failure.");
            provider.Calls.Clear();
            var capped = runs.Start("ollama:default", WorkspaceTools.TextOnly, "Short draft.", 8000, 0, crews, "review").RunId;
            request = runs.Preview(capped);
            runs.Approve(request.PreviewId, request.ConsentScope);
            budget = await NextRuntimeApproval(runs, capped);
            runs.Decide(budget.GetProperty("approvalId").GetString()!, "approve", null, null, null);
            await runs.WaitAsync(capped).WaitAsync(Patience);
            Expect(runs.Get(capped).EndReason == "budget" && provider.Calls.Count == 1 && runs.PendingApprovals(capped).Count == 0,
                "Do not offer a retry that cannot fit in the remaining budget.");
            foreach (var shutdown in new[] { false, true })
            {
                runs.Dispose();
                runs = Open(shutdown ? null : TimeSpan.FromSeconds(2));
                provider.Calls.Clear();
                var waiting = runs.Start("ollama:default", WorkspaceTools.TextOnly, "Wait.", 8000, 0, crews, "review",
                    new RunModels("ollama", "default", ModelApproval: "never")).RunId;
                await NextRuntimeApproval(runs, waiting);
                if (shutdown)
                {
                    runs.Dispose();
                    await runs.WaitAsync(waiting).WaitAsync(Patience);
                    runs = Open();
                }
                else await runs.WaitAsync(waiting).WaitAsync(Patience);
                Expect(runs.Get(waiting).State == "failed" && runs.Get(waiting).EndDetail!.Contains("sent no reply") &&
                    provider.Calls.Count == 1 && runs.PendingApprovals(waiting).Count == 0, "Expiry or shutdown must not replay a suspended turn.");
                ExpectRefusal<InvalidOperationException>(() => runs.Resume(waiting), "Resume bypassed retry consent.");
            }
        }
        finally { runs.Dispose(); DeleteTree(folder); }
        Console.WriteLine("PASS empty and cut-off replies wait for an explicit retry of the exact turn across restart");
    }
}
