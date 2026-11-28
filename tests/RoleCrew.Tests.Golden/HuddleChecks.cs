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
        await DebateCompletion();
        await HuddleCase(null, "Call @coder.", ["lead", "analyst", "coder"], "roster", checkSavedRule: true);
        await HuddleCase(null, new string('\u754c', 135000), ["lead"], "roster", oversized: true);
        await HuddleCase("rule-based", "Ask @outside first, then @coder.", ["lead", "coder", "analyst"], "@coder");
        await HuddleCase("model-selected", "I considered @analyst.\nNext speaker: coder", ["lead", "coder", "analyst"], "nominated");
        await HuddleCase("model-selected", "Next speaker: missing", ["lead", "analyst", "coder"], "fallback");
        await HuddleCase("rule-based", "Ask @coder-extra.", ["lead", "analyst", "coder"], "fallback");
        await HuddleCase("model-selected", "Next speaker: coder", ["lead"], "budget", budget: 6000);
        await HuddleCase(null, "unused", [], "budget", budget: 12);
        await HuddleCase(null, "budget change", ["lead", "analyst"], "roster", tighten: true);
        await HuddleCase(null, "All done.\nHuddle complete", ["lead"], "explicit");
        await HuddleCase(null, "Huddle complete is a possible marker.", ["lead", "analyst", "coder", "lead", "analyst", "coder"], "roster", maxRounds: 2);
        await HuddleCase("model-selected", "Next speaker: coder", ["lead", "coder", "analyst", "coder", "lead", "analyst"],
            "nominated", maxRounds: 2, roundNominee: "coder");
        await HuddleCase(null, "  Member REPLY from LOCAL-analyst! ", ["lead", "analyst", "coder"], "roster", repeated: true);
        await HuddleCase(null, "Member reply from local-analyst", ["lead", "analyst"], "roster", repeated: true, decline: true);
        Console.WriteLine("PASS huddle selection, exact consent, restart, round and budget limits, completion and repeated-point decisions");
    }

    private static async Task DebateCompletion()
    {
        const string id = "analyst-debate";
        var folder = Directory.CreateTempSubdirectory("rolecrew-debate-").FullName;
        var crews = new CrewLibrary(folder, folder);
        // All preset roles inherit this model. Make each try to end the discussion, even without a substantive reply.
        using var provider = new HuddleOllama("Huddle complete", true, false, null);
        RunService Engine() => new(folder, m => new ModelRuntime(new(m.Provider, m.Model, m.Endpoint, m.MaxOutputTokens),
            _ => throw new Exception("Local debate requested a key."), provider));
        var runs = Engine();
        try
        {
            var run = runs.Start("ollama:local-lead", "repo", "Review the figures.", null, 0, crews, id).RunId;
            var journal = new SqliteEventStore(Path.Combine(folder, "events.db"));
            foreach (var speaker in new[] { "debate-analyst", "debate-skeptic", "debate-editor" })
            {
                var preview = runs.Preview(run);
                if (runs.Get(run).State != "awaiting_approval" || preview.Request.AgentId != speaker ||
                    runs.PendingApprovals(run).Single().GetProperty("approvalId").GetString() != preview.PreviewId)
                    throw new Exception($"The debate must wait for {speaker}'s dispatch approval.");
                var instruction = speaker == "debate-editor" ? "If the goal is met" : "leave the final reply to debate-editor";
                if (!preview.Request.Packet.Contains(instruction))
                    throw new Exception($"The approved packet gave {speaker} the wrong completion instructions.");
                runs.Approve(preview.PreviewId, preview.ConsentScope);
                await runs.WaitAsync(run).WaitAsync(TimeSpan.FromSeconds(10));
                if (provider.Calls.Last().Packet != preview.Request.Packet) throw new Exception("The debate dispatched a different instruction.");
                if (speaker == "debate-analyst")
                {
                    var yaml = crews.Get(id, default).Yaml;
                    crews.Save(id, yaml.Replace("completionAgent: debate-editor", "completionAgent: debate-skeptic"), default);
                    runs.Dispose();
                    journal.RecoverAfterTakingOwnership();
                    runs = Engine();
                }
            }
            if (runs.Get(run).State != "completed" || provider.Calls.Count != 3 ||
                journal.Read(run).Last().Data.Payload.GetProperty("reason").GetString() != "debate-editor marked the huddle complete.")
                throw new Exception("The shipped editor must finish after both earlier roles.");
            var template = crews.Get(id, default).Yaml;
            if (crews.Validate(id, template.Replace("completionAgent: debate-skeptic", "completionAgent: missing"), default).Count == 0 ||
                crews.Validate(id, template.Replace("mode: huddle", "mode: delegation").Replace("speakerSelection: round-robin", ""), default).Count == 0)
                throw new Exception("A completion agent must belong to a huddle's roster.");
        }
        finally { runs.Dispose(); Directory.Delete(folder, true); }
    }

    private sealed class HuddleOllama(string leadReply, bool reportUsage, bool secondRound, string? roundNominee) : HttpMessageHandler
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
            var reply = secondRound && Calls.Count > 3 ? "Follow-up " + Calls.Count : model == "local-lead" ? leadReply : "Member reply from " + model;
            if (Calls.Count == 3 && roundNominee != null) reply += "\nNext speaker: " + roundNominee;
            var response = JsonSerializer.Serialize(new { model, done = true, message = new { content = reply },
                prompt_eval_count = reportUsage ? 3 : (int?)null, eval_count = reportUsage ? 2 : (int?)null });
            return new(HttpStatusCode.OK) { Content = new StringContent(response + "\n", Encoding.UTF8, "application/x-ndjson") };
        }
    }

    private static async Task HuddleCase(string? strategy, string leadReply, string[] expected, string reason, long budget = 32000,
        bool checkSavedRule = false, bool oversized = false, int maxRounds = 1, bool repeated = false, bool decline = false, bool tighten = false, string? roundNominee = null)
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-huddle-").FullName;
        var agents = new AgentLibrary(folder, folder);
        var crews = new CrewLibrary(folder, folder);
        using var provider = new HuddleOllama(leadReply, budget != 6000, maxRounds > 1, roundNominee);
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
            if (new[] { "0", "-1", "1.5", "101" }.Any(value => crews.Validate("sales", yaml + "\nmaxRounds: " + value, default).Count == 0) ||
                crews.Validate("sales", CrewYaml + "\nmaxRounds: 2", default).Count == 0)
                throw new Exception("Invalid maximum round count accepted.");
            foreach (var id in new[] { "lead", "analyst", "coder" })
                yaml = yaml.Replace("agent: " + id + "\n", $"agent: {id}\n{(id == "lead" ? "  " : "    ")}instructions: Private direction for {id}.\n");
            if (maxRounds > 1) yaml += "\nmaxRounds: " + maxRounds + "\n";
            crews.Save("sales", yaml, default);
            using var stop = new CancellationTokenSource();
            var host = new HostMethods(stop, new ProfileCredentials(folder), runs) { Crews = crews };
            var run = (await host.RunsStartAsync(new() { CrewId = "ollama:default", CrewFile = "sales", WorkspaceId = "repo",
                Goal = "Discuss the report.", Budget = new() { MaxTokens = budget, MaxUsd = "0" } }, default)).RunId;
            var journal = new SqliteEventStore(Path.Combine(folder, "events.db"));
            if (expected.Length == 0)
            {
                if (runs.Get(run).State != "cancelled" || calls.Count != 0 || runs.PendingApprovals(run).Count != 0 ||
                    !journal.Read(run).Last().Data.Payload.GetProperty("reason").GetString()!.Contains("budget"))
                    throw new Exception("The first speaker exceeded the huddle budget.");
                return;
            }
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
                if (i == 1 && tighten)
                {
                    crews.Save("sales", yaml + "\nmaxTokens: 128", default);
                    runs.Approve(preview.PreviewId, preview.ConsentScope);
                    if (runs.Get(run).State != "cancelled" || calls.Count != 1 || runs.PendingApprovals(run).Count > 0)
                        throw new Exception("A tightened crew budget left an unaffordable dispatch pending.");
                    return;
                }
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
                if (i == 1 && checkSavedRule)
                {
                    var rule = runs.PendingApprovals(run).Single().GetProperty("savableRuleId").GetString();
                    runs.Decide(preview.PreviewId, "approve", null, preview.ConsentScope, rule);
                }
                else runs.Approve(preview.PreviewId, preview.ConsentScope);
                await runs.WaitAsync(run).WaitAsync(TimeSpan.FromSeconds(10));
                if (i == 1 && repeated)
                {
                    var question = runs.PendingApprovals(run).Single();
                    if (question.GetProperty("kind").GetString() != "ask_human" || !question.GetProperty("detail").GetString()!.Contains("analyst"))
                        throw new Exception("The repeated point did not pause for an owner decision.");
                    var questionId = question.GetProperty("approvalId").GetString()!;
                    runs.Dispose();
                    journal.RecoverAfterTakingOwnership();
                    runs = Engine();
                    if (runs.PendingApprovals(run).Single().GetProperty("approvalId").GetString() != questionId)
                        throw new Exception("Restart lost the owner question.");
                    await runs.PauseAsync(run);
                    runs.Resume(run);
                    questionId = runs.PendingApprovals(run).Single().GetProperty("approvalId").GetString()!;
                    runs.Decide(questionId, decline ? "reject" : "approve", "Discuss delivery dates.", null, null);
                    if (decline)
                    {
                        if (runs.Get(run).State != "cancelled" || calls.Count != 2) throw new Exception("Declined loop resumed.");
                        return;
                    }
                    if (!runs.Preview(run).Request.Packet.Contains("Discuss delivery dates.")) throw new Exception("Next speaker lost the owner's answer.");
                }
                if (i == 2 && roundNominee != null && !calls[i].Packet.Contains("Choose the next speaker from lead, analyst, coder."))
                    throw new Exception("Last speaker in a continuing round did not receive the full nomination roster.");
                if (calls[i].Packet != preview.Request.Packet) throw new Exception("Provider received different bytes than approved.");
            }
            if (oversized)
            {
                if (runs.Get(run).State != "failed" || calls.Count != 1 || runs.PendingApprovals(run).Count != 0 ||
                    !journal.Read(run).Last().Data.Payload.GetProperty("reason").GetString()!.Contains("shorter"))
                    throw new Exception("An oversized shared thread produced an unreadable dispatch preview.");
                return;
            }
            var terminal = journal.Read(run).Last().Data.Payload.GetProperty("reason").GetString()!;
            if (!terminal.Contains(budget == 6000 ? "budget" : reason == "explicit" ? "complete" : "round", StringComparison.OrdinalIgnoreCase))
                throw new Exception("Missing termination reason: " + terminal);
            if (runs.Get(run).State != "completed" || calls.Count != expected.Length ||
                !calls.Select(c => c.Model).SequenceEqual(expected.Select(id => "local-" + id)) ||
                budget != 6000 && !journal.Read(run).Where(e => e.Data.Type == "rolecrew.usage.recorded").Select(e => e.Data.Actor.Id).SequenceEqual(expected))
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
