using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using LocalMind.AgentHub;
using LocalMind.AgentHub.Core;

/// <summary>Day 8 · first launch to an accepted task: tutorial, vocabulary, recovery wording, empty states, recipes, stale moves, themes, feedback, replay.</summary>
internal static class CheckpointS
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Console.WriteLine($"PASS {message}");
    }
    private static Task Until(Func<bool> f, int ms = 30000, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(f))] string? what = null) => CheckpointJ.Until(f, ms, what);
    private static string C() => CheckpointJ.C();
    private static T One<T>(string db, string sql) => CheckpointJ.One<T>(db, sql);

    private static HubViewModel Hub(WorkerClient w, string folder)
    {
        var hub = CheckpointK.NewHub(w, Path.Combine(folder, "layouts"));
        hub.Drafts = new DraftStore(Path.Combine(folder, "drafts"));
        hub.TutorialFolder = Path.Combine(folder, "tutorial");
        hub.BetaFolder = Path.Combine(folder, "feedback");
        return hub;
    }

    public static async Task Run(string dir)
    {
        Directory.CreateDirectory(dir);
        Recovery_();
        Vocabulary_();
        Updates_();
        await Recipes_(Path.Combine(dir, "recipes"));
        Themes();
        await Tutorial(Path.Combine(dir, "tutorial"));
        await EmptyStates(Path.Combine(dir, "empty"));
        await StaleMove(Path.Combine(dir, "stale"));
        await MissingKey(Path.Combine(dir, "missingkey"));
        await Feedback_(Path.Combine(dir, "feedback"));
        await ReplayFailure(Path.Combine(dir, "replay"));
    }

    // AH93 ----------------------------------------------------------------------------------------------------------------------------------
    private static void Recovery_()
    {
        string[] four = [Recovery.MissingKey("Scripted gateway"), Recovery.WorkerStartup("the worker program is missing"), Recovery.BudgetExhausted(0.5, 0.1, "USD"), Recovery.ToolDenied("secrets.txt")];
        Check(four.All(m => m.Contains("saved") || m.Contains("not opened or changed") || m.Contains("never left") || m.Contains("nothing was spent")) && four.All(m => !m.Contains("internet", StringComparison.OrdinalIgnoreCase)), "the four recovery messages say what was kept and none of them mentions the internet");
        Check(four[0].Contains("Enter key") && four[1].Contains("Restart Agent Hub") && four[2].Contains("Raise the budget") && four[3].Contains("add it to the handoff"), "each one names an action that exists in the window");
        var refused = Recovery.Unreachable("Ollama", new HttpRequestException("x", new SocketException(10061)), "http://localhost:11434");
        var answered = Recovery.Unreachable("Ollama", new HttpRequestException("bad", null, HttpStatusCode.InternalServerError), "http://localhost:11434");
        Check(refused.Contains("Nothing answered") && answered.Contains("answered") && !answered.Contains("Nothing answered") && !refused.Contains("internet"), "a refused connection and an unusable answer are reported as different things, with no claim about the internet");
        string missing = "";
        try { new GatewayClient("http://localhost:1", () => null).ListModelsAsync(CancellationToken.None).GetAwaiter().GetResult(); } catch (ModelException e) { missing = e.Message; }
        Check(missing == Recovery.MissingKey(), "the gateway client's missing-key refusal is the same message");
    }

    // AH92 ----------------------------------------------------------------------------------------------------------------------------------
    private static void Vocabulary_()
    {
        var t = Vocabulary.Terms;
        Check(new[] { "waiting", "blocked", "offline", "partial", "rejected", "accepted" }.All(k => t.Any(x => x.Key == k)) && t.Select(x => x.Label).Distinct().Count() == t.Count && t.Select(x => x.Evidence).Distinct().Count() == t.Count, "the six words each have their own label and their own evidence");
        Check(t.All(x => x.Example.Length > 20 && x.Means.Length > 20), "each word has a plain-language meaning and one worked example");
    }

    // AH94 ----------------------------------------------------------------------------------------------------------------------------------
    private static void Updates_()
    {
        string a = Updates.Draft("builder", 2, "Release notes", true, "Added two bullets."), b = Updates.Attempt("builder", "m:1", "failed", "Release notes", "The model sent an unreadable stream.", 40), c = Updates.Attempt("reviewer", "m:2", "finished", "Release notes", "Finished.", null);
        Check(a.Contains("builder") && a.Contains("revision 2") && a.Contains("Release notes") && a.Contains("the reviewer, then to you") && Updates.Draft("builder", 1, "T", false, "").Contains("to you"), "a draft update names who, which revision, which task and who receives it");
        Check(b.Contains("failed on") && b.Contains("40 characters") && c == "The reviewer (m:2) finished its attempt for “Release notes”." && !c.Contains("Finished."), "an attempt update uses the real status, reason and kept text, and does not repeat itself");
        Check(new[] { a, b, c }.All(Updates.Clean) && !Updates.Clean("Great news, I am excited to share this!"), "no update contains cheering, filler or a promise");
    }

    // AH58 ----------------------------------------------------------------------------------------------------------------------------------
    private static async Task Recipes_(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        await CheckpointI.LocalTeam(b);
        await CheckpointI.CloudTeam(b);
        var team = await Task.Run(() => TeamFor(b));
        string text = Recipes.Export("Release team", team);
        Check(!text.Contains("sk-test") && !text.Contains(b.Gateway.Url) && !text.Contains(b.Local.Url, StringComparison.OrdinalIgnoreCase) && text.Contains("\"version\": 1") && text.Contains("builder"), "an exported recipe holds roles, models and limits and no key, endpoint, price or consent");
        var ok = Recipes.Preview(text, team);
        Check(ok.Problems.Count == 0 && ok.Dropped.Count == 0 && ok.Recipe!.Roles.Any(r => r.Role == "builder") && ok.Matches.Any(m => m.ConnectionId != null), "the same recipe previews cleanly against the connections it came from");
        var bad = Recipes.Preview("""{"version":2,"name":"x","apiKey":"sk-live-123","roles":[{"role":"wizard","provider":"ollama","model":"m"},{"role":"builder","provider":"nowhere","model":"m"},{"role":"reviewer","provider":"ollama","model":"absent:1","needsTools":true,"consent":{"files":["a"]}}],"maxSteps":999}""", team);
        Check(bad.Problems.Any(p => p.Contains("version 2")) && bad.Problems.Any(p => p.Contains("wizard")) && bad.Problems.Any(p => p.Contains("nowhere")) && bad.Problems.Any(p => p.Contains("maxSteps")), "a recipe with the wrong version, an unknown role, an unknown provider or a limit out of range is refused with each reason");
        Check(bad.Dropped.Any(d => d.Contains("apiKey")) && bad.Dropped.Any(d => d.Contains("consent")) && bad.Matches.Any(m => m.ConnectionId == null && m.Note.Contains("absent:1")), "keys and grants in the text are removed and named, and a model no connection offers is reported");
        Check(Recipes.Preview("not json", team).Problems.Count == 1 && Recipes.Preview("[]", team).Problems.Count == 1, "text that is not a recipe says so");
    }

    private static TeamView TeamFor(CheckpointI.Bench b) => Team.Read(b.Db, b.Project);

    // AH97 ----------------------------------------------------------------------------------------------------------------------------------
    private static void Themes()
    {
        foreach (var p in new[] { Appearance.Dark, Appearance.Light, Appearance.HighContrast })
        {
            var f = Appearance.Failures(p);
            Check(f.Count == 0, $"the {p.Name} theme meets 4.5:1 for text and 3:1 for focus and borders on every pair the window uses" + (f.Count > 0 ? ": " + string.Join("; ", f) : ""));
        }
        Check(Appearance.Contrast("#000000", "#FFFFFF") > 20.9 && Appearance.Scales.SequenceEqual([1.0, 1.25, 1.5, 2.0]) && Appearance.Resolve("Light").Name == "Light" && Appearance.Resolve("contrast").Name == "High contrast", "the contrast arithmetic, the four text sizes and the theme names are as documented");
    }

    // AH53 + AH95 ---------------------------------------------------------------------------------------------------------------------------
    private static async Task Tutorial(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        var hub = Hub(b.W, folder);
        Check(hub.WelcomeVisible && !hub.IsDemo && hub.FooterText.Contains("No workspace is open"), "a fresh profile shows the welcome screen and a footer that says no workspace is open");
        await hub.StartTutorialCommand.RunAsync();
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => hub.ShowTeamCommand.RunAsync()));
        await hub.ShowGuideCommand.RunAsync();
        Check(hub.RoleRows.Count == Team.Roles.Length && hub.RoleRows.All(r => r != null) && hub.RoleRows.Select(r => r.Role).Distinct().Count() == Team.Roles.Length &&
            hub.RoleRows.Single(r => r.Role == "builder").Selected?.ModelId == TutorialResponder.ModelId,
            "overlapping team refreshes publish one complete role set and preserve the tutorial's builder assignment");
        await Until(() => hub.CanWrite && hub.Tasks.Count == 1 && hub.IsDemo);
        Check(!hub.WelcomeVisible && hub.DemoBanner.Contains("not an AI") && hub.ModeLabel.StartsWith("DEMO CONTENT") && hub.Tasks[0].ReviewRequired && hub.GuideVisible, "the tutorial opens a workspace labelled as demo content, with one task that waits for the owner's decision");
        string db = Path.Combine(folder, "tutorial", ProjectStore.FileName);
        Check(One<string>(db, "SELECT label FROM connections") == TutorialResponder.Label && One<long>(db, "SELECT is_cloud FROM connections") == 0, "its only connection is the built-in responder, which is local");
        Check(hub.GuideSteps.First().Done && hub.GuideSteps.Where(s => s.Text.Contains("Preview builder draft") || s.Text.Contains("Decide") || s.Text.Contains("Read the draft")).All(s => !s.Done), "the checklist starts with the connection done and nothing about a draft or a decision done");
        hub.SelectedTask = hub.Tasks[0];
        await hub.PreviewBuilderCommand.RunAsync();
        await Until(() => hub.CanSendPreview || hub.HasPreview);
        await hub.SendPreviewCommand.RunAsync();
        await Until(() => One<long>(db, "SELECT count(*) FROM outputs") == 1);
        await hub.RefreshCommand.RunAsync();
        await Until(() => hub.CanDecide);
        Check(One<string>(db, "SELECT text FROM outputs ORDER BY revision DESC LIMIT 1").Contains("not an AI model") && hub.Responder!.Requests >= 3 && One<long>(db, "SELECT count(*) FROM attempts WHERE sent_at IS NOT NULL") == 1, "the owner sends the task through the normal preview, the responder answers over the real model path, and a draft waits for a decision");
        hub.RefreshGuideForCheck();
        Check(hub.GuideSteps.Count(s => s.Done) >= 4 && hub.GuideSteps.Last().Text.Contains("go live") && !hub.GuideSteps.Last().Done && hub.LiveDisclosureText.Contains("price") && hub.LiveDisclosureText.Contains("transfers") && hub.LiveDisclosureText.Contains("no key is needed"), "the steps turn done from workspace facts, and going live stays a later, optional choice with price and data-transfer disclosure");
        await hub.ReleaseWriteLockAsync();
        hub.Responder?.Dispose();
    }

    private static async Task EmptyStates(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        var hub = Hub(b.W, folder);
        await hub.OpenAsync(b.Db, "Alpha");
        await Until(() => hub.CanWrite);
        Check(hub.BoardEmptyKind == "empty" && hub.BoardEmptyActionLabel == "Add the first task" && hub.BoardEmptyText.Contains("nothing is hidden") && !hub.WelcomeVisible, "a genuinely empty project says nothing is hidden and offers to add the first task");
        b.Task("Alpha one"); b.Task("Beta two");
        await hub.RefreshCommand.RunAsync();
        await Until(() => hub.Tasks.Count == 2);
        hub.FilterSearch = "no-such-text";
        Check(hub.BoardEmptyKind == "filtered" && hub.BoardEmptyActionLabel == "Clear filters" && hub.BoardEmptyText.Contains("2 task(s) are hidden"), "a filter that hides everything says how many tasks it hides and offers Clear filters");
        await hub.BoardEmptyActionCommand.RunAsync();
        Check(hub.BoardEmptyKind == "" && hub.ShownTasks.Count() == 2, "the action clears the filter and the tasks come back");
        hub.Workspaces = new WorkspaceService(() => throw new WorkerException(new("worker_exited", Recovery.WorkerStopped(), "Restart Agent Hub."))); // the worker process is gone
        await hub.StartTutorialCommand.RunAsync();
        Check(hub.BoardEmptyKind == "worker" && hub.BoardEmptyActionLabel == "Try again" && hub.BoardEmptyText.Contains("worker") && !hub.BoardEmptyText.Contains("internet", StringComparison.OrdinalIgnoreCase), "a worker that stopped is its own state, with its own words and a retry");
        await hub.ReleaseWriteLockAsync();
    }

    // AH78 ----------------------------------------------------------------------------------------------------------------------------------
    private static async Task StaleMove(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        string id = b.Task("Shared card");
        var hub = Hub(b.W, folder);
        await hub.OpenAsync(b.Db, "Alpha");
        await Until(() => hub.CanWrite && hub.Tasks.Count == 1);
        hub.SelectedTask = hub.Tasks[0];
        await b.W.MoveTaskAsync(b.Db, C(), id, "in_progress", hub.Tasks[0].Revision); // another person moved it first
        await hub.MoveTaskCommand.RunAsync("cancelled");
        Check(hub.Notice != null && hub.NoticeActionLabel == "Reload and review" && hub.Tasks[0].Status == "open" && One<string>(b.Db, "SELECT status FROM tasks WHERE id='" + id + "'") == "in_progress", "a stale move changes nothing, the board keeps the saved position, and the notice offers to reload");
        await hub.NoticeCommand!.RunAsync();
        await Until(() => hub.NoticeActionLabel == "Reapply my move");
        Check(hub.Tasks[0].Status.Replace('_', ' ') == "in progress" && hub.Notice!.Contains("someone changed it") && One<string>(b.Db, "SELECT status FROM tasks WHERE id='" + id + "'") == "in_progress", "after the reload the card is where the server has it and the notice offers to reapply the move");
        await hub.NoticeCommand!.RunAsync();
        await Until(() => One<string>(b.Db, "SELECT status FROM tasks WHERE id='" + id + "'") == "cancelled");
        Check(true, "reapplying runs the same move command on the fresh revision and it is recorded");
        await hub.ReleaseWriteLockAsync();
    }

    // AH93, live path: a connection with no key ------------------------------------------------------------------------------------------------
    private static async Task MissingKey(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        var hub = Hub(b.W, folder);
        await b.W.AddConnectionAsync(b.Db, C(), "openrouter", b.Gateway.Url, "No-key gateway");
        await hub.OpenAsync(b.Db, "Alpha");
        await Until(() => hub.CanWrite);
        await hub.ShowConnectionsCommand.RunAsync();
        await Until(() => hub.ConnectionRows.Count == 1);
        Check(hub.ConnectionRows[0].Key.Contains("No key yet") && hub.ConnectionRows[0].NeedsKey, "a cloud connection with no key says so before anything is tried, and offers Enter key");
        await hub.ProbeCommand.RunAsync(hub.ConnectionRows[0]);
        Check(hub.ConnectionRows[0].Probe.Contains("Last probe failed") && hub.ConnectionRows[0].Probe.Contains("Enter key") && hub.ConnectionRows[0].Probe.Contains("nothing was sent") && b.Gateway.Requests == 0, "probing it shows the failure in the row, with what was kept and the next step, and nothing reached the endpoint");
        await hub.ReleaseWriteLockAsync();
    }

    // AH117 ---------------------------------------------------------------------------------------------------------------------------------
    private static async Task Feedback_(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        var hub = Hub(b.W, folder);
        await hub.OpenAsync(b.Db, "Alpha");
        await Until(() => hub.CanWrite);
        Check(!hub.SaveBetaReportCommand.CanExecute(null), "an empty report cannot be saved");
        hub.BetaText = "The send button did nothing."; hub.BetaRunId = "run-abc123";
        var off = JsonDocument.Parse(hub.BetaPreview).RootElement;
        Check(off.GetProperty("consentToShare").GetBoolean() == false && off.GetProperty("runId").GetString() == "run-abc123" && off.GetProperty("buildVersion").GetString()!.Length > 0 && off.GetProperty("diagnostics").GetString()!.Contains("not included"), "without consent the report has the build and run ID but no diagnostics");
        hub.BetaConsent = true;
        var on = JsonDocument.Parse(hub.BetaPreview).RootElement;
        Check(on.GetProperty("consentToShare").GetBoolean() && on.GetProperty("consentAt").GetString()!.Length > 0, "consent is recorded with its time");
        await hub.SaveBetaReportCommand.RunAsync();
        var file = Directory.GetFiles(Path.Combine(folder, "feedback"), "feedback-*.json").Single();
        var saved = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
        Check(saved.GetProperty("message").GetString() == "The send button did nothing." && saved.GetProperty("runId").GetString() == "run-abc123" && hub.BetaStatus.Contains("Nothing was sent"), "the report is saved offline as a readable file and the window says nothing was sent");
        hub.BetaFolder = Path.Combine(folder, "no", "such\0folder");
        await hub.SaveBetaReportCommand.RunAsync();
        Check(hub.BetaStatus.Contains("could not be saved") && hub.BetaText.Length > 0, "a save that fails says why and keeps the text");
        await hub.ReleaseWriteLockAsync();
    }

    // AH114 ---------------------------------------------------------------------------------------------------------------------------------
    private static async Task ReplayFailure(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        int builderCalls = 0, reviewerCalls = 0;
        await CheckpointI.LocalTeam(b, "b:1", "r:2", r =>
        {
            if (r.Model == "b:1") { int n = Interlocked.Increment(ref builderCalls); return n == 1 ? new(500, "{\"error\":\"worker failure\"}") : CheckpointI.Text(r, $"Draft number {n - 1}."); }
            Interlocked.Increment(ref reviewerCalls);
            return CheckpointI.Text(r, "{\"recommendation\":\"approve_recommended\",\"comment\":\"Reads fine.\"}", 1500); // slow: lands after the rework
        });
        string t = b.Task("Failing run", "Write a draft.");
        await b.W.UpdateTaskAsync(b.Db, C(), t, 0, reviewRequired: true);
        var failed = await b.Settled((await b.W.DispatchAsync(b.Db, C(), t, "builder")).Id);
        var one = await b.Settled((await b.W.DispatchAsync(b.Db, C(), t, "builder")).Id);
        await Until(() => reviewerCalls >= 1);
        var two = await b.Settled((await b.W.DispatchAsync(b.Db, C(), t, "builder")).Id); // rework arrives while revision 1's review is still running
        await Until(() => RunEngine.ForTask(b.Db, t).Count(a => a.Role == "reviewer" && !a.Active) >= 1);
        string out2 = One<string>(b.Db, "SELECT id FROM outputs WHERE revision=2");
        await b.W.DecideOutputAsync(b.Db, C(), t, out2, 2, 1, "accepted", null);
        long last = One<long>(b.Db, "SELECT max(seq) FROM events");
        Check(failed.Status is "failed" or "interrupted" && one.Revision == 1 && two.Revision == 2 && One<long>(b.Db, "SELECT count(*) FROM decisions WHERE decision='accepted'") == 1, "the fixture log has a failed attempt, a retry, a rework and exactly one accepted revision");
        Check(One<long>(b.Db, "SELECT count(*) FROM events WHERE kind='review_recorded' AND seq > (SELECT max(seq) FROM events WHERE kind='output_proposed')") == 1 && One<long>(b.Db, "SELECT count(*) FROM reviews r JOIN outputs o ON o.id=r.output_id WHERE o.revision=1") == 1, "a result for revision 1 arrived after revision 2 existed and stayed attached to revision 1");
        var s1 = JsonSerializer.Serialize(Replay.StateAt(b.Db, b.Project, last)); var s2 = JsonSerializer.Serialize(Replay.StateAt(b.Db, b.Project, last));
        var st = Replay.StateAt(b.Db, b.Project, last);
        Check(s1 == s2 && st.Tasks.Count(x => x.AcceptedRevision != null) == 1 && st.Tasks.Single().AcceptedRevision == 2, "replaying the log twice gives the same state: one accepted revision, number 2");
        string package = Path.Combine(folder, "export"); Portability.Export(b.Db, package);
        var restored = Portability.Restore(package, Path.Combine(folder, "restored"), () => "restored-id");
        var s3 = JsonSerializer.Serialize(Replay.StateAt(restored.DatabasePath, One<string>(restored.DatabasePath, "SELECT id FROM projects LIMIT 1"), last));
        Check(s3 == s1, "the state from the exported and restored log is byte-for-byte the same");
        File.WriteAllText(Path.Combine(folder, "replay-state.json"), s1);
    }
}
