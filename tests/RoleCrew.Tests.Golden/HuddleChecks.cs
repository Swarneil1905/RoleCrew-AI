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
        // Exercise all formatting variants without creating a database and restarting a crew for every spelling.
        using var cases = JsonDocument.Parse(File.ReadAllText(Path.Combine("tests", "shared", "huddle-markers.json")));
        foreach (var suffix in new[] { "", "\r\n \t\r\n\r\n" })
        {
            foreach (var line in cases.RootElement.GetProperty("complete").EnumerateArray())
                Expect(HuddleReply.Parse("Report ready.\r\n" + line.GetString() + suffix, "round-robin") == new HuddleReply("Report ready.", true, null),
                    $"Unrecognized completion: {line}.");
            foreach (var line in cases.RootElement.GetProperty("nominate").EnumerateArray())
                Expect(HuddleReply.Parse("Report ready.\r\n" + line.GetString() + suffix, "model-selected") == new HuddleReply("Report ready.", false, "coder"),
                    $"Unrecognized nomination: {line}.");
            foreach (var line in cases.RootElement.GetProperty("prose").EnumerateArray())
            {
                var text = line.GetString() + suffix;
                Expect(HuddleReply.Parse(text, "model-selected") == new HuddleReply(text, false, null), $"Misread prose: {line}.");
            }
        }
        await HuddleCase(null, "Report ready.\r\n**Huddle complete**\r\n \t\r\n", ["lead"], "explicit");
        await HuddleCase("model-selected", "Report ready.\n> _NEXT SPEAKER: CODER_!\n\n", ["lead", "coder", "analyst"], "nominated");
        await HuddleCase(null, "**Huddle complete**", ["lead", "analyst"], "roster", completionAgent: "analyst");
        await HuddleCase("model-selected", "Member reply from local-analyst\n**Next speaker: analyst**",
            ["lead", "analyst", "coder"], "nominated", repeated: true);
        Console.WriteLine("PASS shared huddle marker cases, designated closer and repeated points");
        await HuddleCase(null, "Call @coder.", ["lead", "analyst", "coder"], "roster", checkSavedRule: true);
        await HuddleCase(null, "All done.\nHuddle complete", ["lead"], "explicit", git: true);
        await HuddleCase(null, new string('\u754c', 135000), ["lead"], "roster", oversized: true);
        await HuddleCase("rule-based", "Ask @outside first, then @coder.", ["lead", "coder", "analyst"], "@coder");
        await HuddleCase("model-selected", "I considered @analyst.\nNext speaker: coder", ["lead", "coder", "analyst"], "nominated");
        await HuddleCase("model-selected", "Next speaker: missing", ["lead", "analyst", "coder"], "fallback");
        await HuddleCase("rule-based", "Ask @coder-extra.", ["lead", "analyst", "coder"], "fallback");
        await HuddleCase("model-selected", "Next speaker: coder", ["lead"], "budget", budget: 6000);
        await HuddleCase(null, "unused", [], "budget", budget: 12);
        await HuddleCase(null, "budget change", ["lead", "analyst"], "roster", tighten: true);
        await HuddleCase(null, "Huddle complete", ["lead", "analyst"], "roster", completionAgent: "analyst");
        await HuddleCase(null, "All done.\nHuddle complete", ["lead"], "explicit");
        await HuddleCase(null, "Huddle complete is a possible marker.", ["lead", "analyst", "coder", "lead", "analyst", "coder"], "roster", maxRounds: 2);
        await HuddleCase("model-selected", "Next speaker: coder", ["lead", "coder", "analyst", "coder", "lead", "analyst"],
            "nominated", maxRounds: 2, roundNominee: "coder");
        await HuddleCase(null, "  Member REPLY from LOCAL-analyst! ", ["lead", "analyst", "coder"], "roster", repeated: true);
        await HuddleCase(null, "Member reply from local-analyst", ["lead", "analyst"], "roster", repeated: true, decline: true);
        Console.WriteLine("PASS huddle selection, exact consent, restart, round and budget limits, completion and repeated-point decisions");
    }

    private sealed class HuddleOllama(string leadReply, bool reportUsage, bool secondRound, string? roundNominee, string? completionAgent = null) : HttpMessageHandler
    {
        internal List<(string Model, string Packet)> Calls { get; } = [];
        internal HashSet<string> Tools { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri?.AbsoluteUri != "http://localhost:11434/api/chat") throw new Exception("Unexpected huddle destination.");
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var model = body.RootElement.GetProperty("model").GetString()!;
            var message = body.RootElement.GetProperty("messages").EnumerateArray().Single();
            if (body.RootElement.TryGetProperty("tools", out var offered))
                foreach (var tool in offered.EnumerateArray()) Tools.Add(tool.GetProperty("function").GetProperty("name").GetString()!);
            if (Tools.Any(name => name is not ("list_files" or "read_file" or "search" or "propose_write"))) throw new Exception("Huddle exposed delegation tools.");
            Calls.Add((model, message.GetProperty("content").GetString()!));
            var reply = secondRound && Calls.Count > 3 ? "Follow-up " + Calls.Count : model == "local-lead" ? leadReply : "Member reply from " + model;
            if (model == "local-" + completionAgent) reply += "\nHuddle complete";
            if (Calls.Count == 3 && roundNominee != null) reply += "\nNext speaker: " + roundNominee;
            var response = JsonSerializer.Serialize(new { model, done = true, message = new { content = reply },
                prompt_eval_count = reportUsage ? 3 : (int?)null, eval_count = reportUsage ? 2 : (int?)null });
            return new(HttpStatusCode.OK) { Content = new StringContent(response + "\n", Encoding.UTF8, "application/x-ndjson") };
        }
    }

    private static async Task HuddleCase(string? strategy, string leadReply, string[] expected, string reason, long budget = 32000,
        bool checkSavedRule = false, bool oversized = false, int maxRounds = 1, bool repeated = false, bool decline = false, bool tighten = false, string? roundNominee = null, string? completionAgent = null, bool git = false)
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-huddle-").FullName;
        var workspace = git ? MakeRepository(Path.Combine(folder, "work"), ("src/Sales.cs", "var header = reader.ReadLine();\n")) : "repo";
        var agents = new AgentLibrary(folder, folder);
        var crews = new CrewLibrary(folder, folder);
        using var provider = new HuddleOllama(leadReply, budget != 6000, maxRounds > 1, roundNominee, completionAgent);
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
            if (completionAgent != null)
            {
                if (crews.Validate("sales", yaml + "\ncompletionAgent: outside", default).Count == 0 ||
                    crews.Validate("sales", CrewYaml + "\ncompletionAgent: " + completionAgent, default).Count == 0)
                    throw new Exception("A completion agent must belong to a huddle's roster.");
                yaml += "\ncompletionAgent: " + completionAgent;
            }
            if (maxRounds > 1) yaml += "\nmaxRounds: " + maxRounds + "\n";
            crews.Save("sales", yaml, default);
            using var stop = new CancellationTokenSource();
            var host = new HostMethods(stop, new ProfileCredentials(folder), runs) { Crews = crews };
            var run = (await host.RunsStartAsync(new() { CrewId = "ollama:default", CrewFile = "sales", WorkspaceId = workspace,
                Goal = "Discuss the report.", Budget = new() { MaxTokens = budget, MaxUsd = "0" } }, default)).RunId;
            var journal = new SqliteEventStore(Path.Combine(folder, "events.db"));
            if (expected.Length == 0)
            {
                if (runs.Get(run).State != "cancelled" || calls.Count != 0 || runs.PendingApprovals(run).Count != 0 ||
                    !journal.Read(run).Last().Data.Payload.GetProperty("reason").GetString()!.Contains("budget"))
                    throw new Exception("The first speaker exceeded the huddle budget.");
                if (runs.Get(run).EndReason != "budget") throw new Exception("A budget stop must say budget.");
                if (runs.Get(run).MaxTokens != budget) throw new Exception("The token budget was not recorded, so it cannot be raised.");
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
                    // This preview fits alone, but not with the first speaker's five settled tokens.
                    var cap = preview.EstTokensIn + preview.EstTokensOut + 4;
                    crews.Save("sales", yaml + "\nmaxTokens: " + cap, default);
                    runs.Approve(preview.PreviewId, preview.ConsentScope);
                    if (runs.Get(run).State != "cancelled" || calls.Count != 1 || runs.PendingApprovals(run).Count > 0)
                        throw new Exception("A tightened crew budget left an unaffordable dispatch pending.");
                    if (runs.Get(run).EndReason != "budget") throw new Exception("A tightened budget must end as budget.");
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
                await runs.WaitAsync(run).WaitAsync(Patience);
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
                        if (runs.Get(run).EndReason != "owner_stopped") throw new Exception("Declining the question is the owner stopping.");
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
                if (runs.Get(run).EndReason != "failed") throw new Exception("An oversized thread must end as failed.");
                return;
            }
            if (!provider.Tools.SetEquals(git ? ["list_files", "read_file", "search", "propose_write"] : []))
                throw new Exception("Huddle members must get the workspace tools exactly when the workspace is a git repository.");
            var terminal = journal.Read(run).Last().Data.Payload.GetProperty("reason").GetString()!;
            if (!terminal.Contains(budget == 6000 ? "budget" : reason == "explicit" || completionAgent != null ? "complete" : "round", StringComparison.OrdinalIgnoreCase))
                throw new Exception("Missing termination reason: " + terminal);
            if (runs.Get(run).State != "completed" || calls.Count != expected.Length ||
                !calls.Select(c => c.Model).SequenceEqual(expected.Select(id => "local-" + id)) ||
                budget != 6000 && !journal.Read(run).Where(e => e.Data.Type == "rolecrew.usage.recorded").Select(e => e.Data.Actor.Id).SequenceEqual(expected))
                throw new Exception("Huddle did not finish exactly one roster pass.");
            var want = budget == 6000 ? "budget" : reason == "explicit" || completionAgent != null ? "crew_finished" : "round_limit";
            if (runs.Get(run).EndReason != want) throw new Exception("The run ended as " + runs.Get(run).EndReason + ", not " + want + ".");
            if (want == "crew_finished")
            {
                // A finished crew waits for the owner. Only accepting makes the run Done.
                runs.Accept(run);
                if (runs.Get(run).EndReason != "accepted" || runs.Get(run).State != "completed") throw new Exception("Accepting did not record acceptance.");
                try { runs.Accept(run); throw new Exception("A run was accepted twice."); } catch (InvalidOperationException) { }
            }
            else try { runs.Accept(run); throw new Exception("A limit stop was accepted."); } catch (InvalidOperationException) { }
            if (want == "round_limit")
            {
                // Raising the limit starts a run that is allowed that many rounds.
                var raised = runs.Start("ollama:default", "repo", "Discuss the report.", budget, 0, crews, "sales", new RunModels(MaxRounds: maxRounds + 1)).RunId;
                if (journal.Read(raised).First().Data.Payload.GetProperty("maxRounds").GetInt32() != maxRounds + 1) throw new Exception("The raised round limit was not recorded.");
            }
            if (checkSavedRule)
            {
                crews.Save("sales", yaml, default);
                var again = runs.Start("ollama:default", "repo", "Discuss the report.", budget, 0, crews, "sales").RunId;
                var opening = runs.Preview(again);
                runs.Approve(opening.PreviewId, opening.ConsentScope);
                // The saved worker grant can schedule its own supervised task as the lead's task finishes.
                await runs.WaitAsync(again).WaitAsync(Patience);
                await runs.WaitAsync(again).WaitAsync(Patience);
                if (calls.Count != expected.Length + 2 || runs.Preview(again).Request.AgentId != expected[2])
                    throw new Exception("The exact saved worker grant was not honored, or covered a different speaker.");
                runs.Reject(runs.Preview(again).PreviewId);
                var changed = runs.Start("ollama:default", "repo", "Discuss a different report.", budget, 0, crews, "sales").RunId;
                var newOpening = runs.Preview(changed);
                runs.Approve(newOpening.PreviewId, newOpening.ConsentScope);
                await runs.WaitAsync(changed).WaitAsync(Patience);
                if (runs.Preview(changed).Request.AgentId != expected[1] || calls.Count != expected.Length + 3)
                    throw new Exception("A saved worker grant authorized a different shared thread.");
                runs.Reject(runs.Preview(changed).PreviewId);
            }
        }
        finally { runs.Dispose(); DeleteTree(folder); }
    }
}
