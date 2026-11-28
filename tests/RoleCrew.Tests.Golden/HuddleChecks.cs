using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Host;
using RoleCrew.Protocol;
using System.Net;
using System.Text;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private static async Task HuddleChecks()
    {
        await HuddleCase(null, "Call @coder.", ["lead", "analyst", "coder"], "roster", checkSavedRule: true);
        await HuddleCase(null, new string('\u754c', 135000), ["lead"], "roster", oversized: true);
        await HuddleCase("rule-based", "Ask @outside first, then @coder.", ["lead", "coder", "analyst"], "@coder");
        await HuddleCase("model-selected", "I considered @analyst.\nNext speaker: coder", ["lead", "coder", "analyst"], "nominated");
        await HuddleCase("model-selected", "Next speaker: missing", ["lead", "analyst", "coder"], "fallback");
        await HuddleCase("rule-based", "Ask @coder-extra.", ["lead", "analyst", "coder"], "fallback");
        await HuddleCase("model-selected", "Next speaker: coder", ["lead", "coder"], "nominated", budget: 6000);
        Console.WriteLine("PASS huddle selection, exact consent, replay, shared thread and bounded dispatch");
    }

    private sealed class HuddleOllama(string leadReply, bool reportUsage) : HttpMessageHandler
    {
        internal List<(string Model, string Packet)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri?.AbsoluteUri != "http://localhost:11434/api/chat") throw new Exception("Unexpected huddle destination.");
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var model = body.RootElement.GetProperty("model").GetString()!;
            var message = body.RootElement.GetProperty("messages").EnumerateArray().Single();
            if (body.RootElement.TryGetProperty("tools", out _)) throw new Exception("Huddle exposed delegation tools.");
            Calls.Add((model, message.GetProperty("content").GetString()!));
            var reply = model == "local-lead" ? leadReply : "Member reply from " + model;
            var response = JsonSerializer.Serialize(new { model, done = true, message = new { content = reply },
                prompt_eval_count = reportUsage ? 3 : (int?)null, eval_count = reportUsage ? 2 : (int?)null });
            return new(HttpStatusCode.OK) { Content = new StringContent(response + "\n", Encoding.UTF8, "application/x-ndjson") };
        }
    }

    private static async Task HuddleCase(string? strategy, string leadReply, string[] expected, string reason, long budget = 32000,
        bool checkSavedRule = false, bool oversized = false)
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-huddle-").FullName;
        var agents = new AgentLibrary(folder, folder);
        var crews = new CrewLibrary(folder, folder);
        using var provider = new HuddleOllama(leadReply, budget != 6000);
        var calls = provider.Calls;
        RunService Engine() => new(folder, model => new ModelRuntime(new(model.Provider, model.Model, model.Endpoint, model.MaxOutputTokens),
            _ => throw new Exception("Local huddles must not access provider keys."), provider));
        RunService runs = Engine();
        try
        {
            foreach (var id in new[] { "lead", "analyst", "coder" })
                agents.Save(id, $"---\nname: {id}\ndescription: Member\nmodel: local-{id}\n---\nDiscuss.", default);
            var yaml = CrewYaml.Replace("mode: delegation", "mode: huddle" + (strategy == null ? "" : "\nspeakerSelection: " + strategy));
            if (crews.Validate("sales", CrewYaml.Replace("delegation", "huddle\nspeakerSelection: unknown"), default).Count == 0 ||
                crews.Validate("sales", CrewYaml.Replace("delegation", "delegation\nspeakerSelection: round-robin"), default).Count == 0)
                throw new Exception("Invalid speaker strategy accepted.");
            foreach (var id in new[] { "lead", "analyst", "coder" })
                yaml = yaml.Replace("agent: " + id + "\n", $"agent: {id}\n{(id == "lead" ? "  " : "    ")}instructions: Private direction for {id}.\n");
            crews.Save("sales", yaml, default);
            using var stop = new CancellationTokenSource();
            var host = new HostMethods(stop, new ProfileCredentials(folder), runs) { Crews = crews };
            var run = (await host.RunsStartAsync(new() { CrewId = "ollama:default", CrewFile = "sales", WorkspaceId = "repo",
                Goal = "Discuss the report.", Budget = new() { MaxTokens = budget, MaxUsd = "0" } }, default)).RunId;
            var journal = new SqliteEventStore(Path.Combine(folder, "events.db"));
            for (var i = 0; i < expected.Length; ++i)
            {
                var id = expected[i];
                var preview = runs.Preview(run);
                if (runs.Get(run).State != "awaiting_approval" || preview.Request.AgentId != id || calls.Count != i ||
                    preview.Request.Model != "local-" + id || runs.UsesCrewTools(run) || !preview.Request.Packet.Contains("Discuss the report."))
                    throw new Exception($"Incorrect huddle preview for {id} ({strategy}).");
                if (!preview.Request.Packet.StartsWith($"Private direction for {id}.\n\n") ||
                    expected.Where(other => other != id).Any(other => preview.Request.Packet.Contains($"Private direction for {other}.")))
                    throw new Exception("Huddle mixed the speakers' private instructions.");
                if (i > 0 && !preview.Request.Packet.Contains(leadReply)) throw new Exception("Missing shared thread.");
                if (i == 2 && !preview.Request.Packet.Contains("Member reply from local-" + expected[1]))
                    throw new Exception("Third speaker did not receive the second speaker's reply.");
                if (strategy == "model-selected" && i == 0 && !preview.Request.Packet.Contains("Next speaker:"))
                    throw new Exception("Model selection instruction missing from approved packet.");
                var selections = journal.Read(run).Where(x => x.Data.Type == "rolecrew.huddle.speaker_selected").ToArray();
                var payload = selections.Last().Data.Payload;
                if (selections.Length != i + 1 || payload.GetProperty("agentId").GetString() != id ||
                    payload.GetProperty("strategy").GetString() != (strategy ?? "round-robin") ||
                    (i == 1 && !payload.GetProperty("reason").GetString()!.Contains(reason, StringComparison.OrdinalIgnoreCase)))
                    throw new Exception($"Missing huddle selection evidence for {id}.");
                if (i == 1)
                {
                    // The new process must use the saved roster/choice; the current crew file has changed.
                    crews.Save("sales", CrewYaml, default);
                    runs.Dispose();
                    journal.RecoverAfterTakingOwnership();
                    runs = Engine();
                    if (runs.Preview(run).PreviewId != preview.PreviewId) throw new Exception("Restart changed selected speaker.");
                }
                try { runs.Approve(preview.PreviewId, "wrong"); throw new Exception("Wrong consent accepted."); }
                catch (InvalidOperationException) { }
                if (budget == 6000 && i == 1)
                {
                    try { runs.Approve(preview.PreviewId, preview.ConsentScope); throw new Exception("Over-budget huddle dispatched."); }
                    catch (InvalidOperationException ex) when (ex.Message.Contains("budget")) { }
                    runs.Reject(preview.PreviewId);
                    if (calls.Count != 1 || runs.Get(run).State != "cancelled") throw new Exception("Rejected speaker ran.");
                    return;
                }
                if (i == 1 && checkSavedRule)
                {
                    var rule = runs.PendingApprovals(run).Single().GetProperty("savableRuleId").GetString();
                    runs.Decide(preview.PreviewId, "approve", null, preview.ConsentScope, rule);
                }
                else runs.Approve(preview.PreviewId, preview.ConsentScope);
                await runs.WaitAsync(run).WaitAsync(TimeSpan.FromSeconds(10));
                if (calls[i].Packet != preview.Request.Packet) throw new Exception("Provider received different bytes than approved.");
            }
            if (oversized)
            {
                if (runs.Get(run).State != "failed" || calls.Count != 1 || runs.PendingApprovals(run).Count != 0 ||
                    !journal.Read(run).Last().Data.Payload.GetProperty("reason").GetString()!.Contains("shorter"))
                    throw new Exception("An oversized shared thread produced an unreadable dispatch preview.");
                return;
            }
            if (runs.Get(run).State != "completed" || calls.Count != expected.Length ||
                !calls.Select(c => c.Model).SequenceEqual(expected.Select(id => "local-" + id)) ||
                !journal.Read(run).Where(e => e.Data.Type == "rolecrew.usage.recorded").Select(e => e.Data.Actor.Id).SequenceEqual(expected))
                throw new Exception("Huddle did not finish exactly one roster pass.");
            if (checkSavedRule)
            {
                crews.Save("sales", yaml, default);
                var again = runs.Start("ollama:default", "repo", "Discuss the report.", budget, 0, crews, "sales").RunId;
                var opening = runs.Preview(again);
                runs.Approve(opening.PreviewId, opening.ConsentScope);
                // The saved worker grant can schedule its own supervised task as the lead's task finishes.
                await runs.WaitAsync(again).WaitAsync(TimeSpan.FromSeconds(10));
                await runs.WaitAsync(again).WaitAsync(TimeSpan.FromSeconds(10));
                if (calls.Count != expected.Length + 2 || runs.Preview(again).Request.AgentId != expected[2])
                    throw new Exception("The exact saved worker grant was not honored, or covered a different speaker.");
                runs.Reject(runs.Preview(again).PreviewId);
                var changed = runs.Start("ollama:default", "repo", "Discuss a different report.", budget, 0, crews, "sales").RunId;
                var newOpening = runs.Preview(changed);
                runs.Approve(newOpening.PreviewId, newOpening.ConsentScope);
                await runs.WaitAsync(changed).WaitAsync(TimeSpan.FromSeconds(10));
                if (runs.Preview(changed).Request.AgentId != expected[1] || calls.Count != expected.Length + 3)
                    throw new Exception("A saved worker grant authorized a different shared thread.");
                runs.Reject(runs.Preview(changed).PreviewId);
            }
        }
        finally { runs.Dispose(); Directory.Delete(folder, true); }
    }
}
