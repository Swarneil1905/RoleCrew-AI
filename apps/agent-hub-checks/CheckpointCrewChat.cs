using LocalMind.AgentHub;
using LocalMind.AgentHub.Core;
using Microsoft.Data.Sqlite;
using System.Text.Json;

internal static class CheckpointCrewChat
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }
    public static async Task Run(string folder)
    {
        string chartText = "```chart\n{\"type\":\"bar\",\"title\":\"Recorded totals\",\"points\":[{\"label\":\"North\",\"value\":12}]}\n```";
        var chartRow = new ChannelRow(new(1, "2026-11-22T12:00:00Z", "project", "task", "Totals", null, "agent", "builder", "reply", chartText, null));
        var chartHub = new HubViewModel();
        ChartArtifact? opened = null;
        chartHub.OpenChartWindow = a => opened = a;
        Check(chartRow.HasInteractiveChart && chartHub.TryOpenMessageChart(chartRow.Text, "Totals · builder") && opened is { Source: "model", Title: "Recorded totals", Context: "Totals · builder" } && opened.Points.Single().Value == 12,
            "channel and sidecar chart affordance opens the exact message chart and its context");
        Check(!HubViewModel.HasMessageChart("Ordinary reply") && !HubViewModel.HasMessageChart("```chart\n{bad}\n```"), "ordinary or malformed messages have no interactive chart affordance");
        await using var b = await CheckpointI.NewBench(Path.Combine(folder, "one"));
        await CheckpointI.LocalTeam(b, answer: r => CheckpointI.Text(r, chartText));
        await b.W.AssignRoleAsync(b.Db, CheckpointJ.C(), b.Project, "planner", b.LocalConn!, "builder-a:1");
        await b.W.SetProjectSettingsAsync(b.Db, CheckpointJ.C(), b.Settings with { AutoReview = false });
        string task = b.Task("First exchange", "Write a short answer"), other = b.Task("Second exchange", "Different scope");
        HubViewModel MakeHub()
        {
            var h = CheckpointK.NewHub(b.W, Path.Combine(folder, "layouts"));
            h.Drafts = new DraftStore(Path.Combine(folder, "drafts"));
            return h;
        }
        var hub = MakeHub();
        await hub.OpenAsync(b.Db, "One");
        await hub.ShowTeamCommand.RunAsync();
        await hub.OpenMenuCommand.RunAsync();
        hub.MenuQuery = "builder-a:1";
        var sameModel = hub.MenuEntries.Where(e => e.Kind == "agent").ToArray();
        Check(sameModel.Length == 2, "command search finds both role assignments sharing a model");
        await hub.RunMenuEntryCommand.RunAsync(sameModel.Single(e => e.Title.Contains("planner", StringComparison.OrdinalIgnoreCase)));
        Check(hub.OverviewVisible && hub.CrewConversationTab && !hub.MenuOpen &&
            hub.CrewRecipients.Where(r => r.Selected).Select(r => r.Role).SequenceEqual(["planner"]),
            "opening a model search result starts the selected role conversation without dispatching work");
        hub.SelectedTask = null;
        hub.SelectCrewRecipients(["planner", "builder"]);
        hub.InstructionText = "Only the two selected roles should receive this.";
        Check(!hub.PreviewInstructionCommand.CanExecute(null) && !hub.SendInstructionCommand.CanExecute(null), "project entry requires an explicit real task target");
        hub.OpenCrewExchange(task);
        await hub.PreviewInstructionCommand.RunAsync();
        Check(hub.HasInstructionPreview && hub.CrewPackets.Contains("planner · builder-a:1") && hub.CrewPackets.Contains("builder · builder-a:1") && !hub.CrewPackets.Contains("reviewer ·"), "two roles sharing one model retain distinct packets and omit the third role");
        hub.SelectCrewRecipient("reviewer");
        Check(!hub.HasInstructionPreview && hub.CrewPackets.Length == 0, "recipient changes invalidate the exact preview");
        hub.SelectCrewRecipients(["planner", "builder"]);
        await hub.PreviewInstructionCommand.RunAsync();
        await hub.SendInstructionCommand.RunAsync();
        await CheckpointJ.Until(() => RunEngine.ForTask(b.Db, task).Count >= 2);
        var attempts = RunEngine.ForTask(b.Db, task);
        Check(attempts.Select(a => a.Role).Order().SequenceEqual(new[] { "builder", "planner" }) && attempts.All(a => a.RequestedModel == "builder-a:1"), "send dispatches exactly the chosen role subset through the real worker");
        await CheckpointJ.Until(() => RunEngine.ForTask(b.Db, task).All(a => !a.Active));
        // Seed exact completed-reply events (the same shape as sales conversations), retaining the real runs and recipients.
        // Also reproduce the empty event ID emitted by older planner completions, without changing the persisted command/run link.
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = b.Db, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
        {
            db.Open();
            foreach (var a in attempts)
            {
                using var cmd = db.CreateCommand();
                cmd.CommandText = "UPDATE attempts SET partial_text=$text WHERE id=$id; UPDATE events SET detail=json_set(detail,'$.id','') WHERE command_id=$command AND $role='planner'; INSERT INTO events(command_id,task_id,kind,detail,created_at,event_schema) VALUES($fixture,$task,'attempt_finished',$detail,$at,2);";
                cmd.Parameters.AddWithValue("$text", chartText); cmd.Parameters.AddWithValue("$id", a.Id);
                cmd.Parameters.AddWithValue("$command", "finish-" + a.Id); cmd.Parameters.AddWithValue("$role", a.Role);
                cmd.Parameters.AddWithValue("$fixture", "scope-reply-fixture-" + a.Id); cmd.Parameters.AddWithValue("$task", task);
                cmd.Parameters.AddWithValue("$detail", JsonSerializer.Serialize(new { id = a.Id, detail = "Recorded chart reply fixture" }));
                cmd.Parameters.AddWithValue("$at", DateTime.UtcNow.ToString("O"));
                cmd.ExecuteNonQuery();
            }
        }
        await hub.RefreshCommand.RunAsync();
        hub.OpenCrewExchange(task);
        await hub.PollAsync();
        await CheckpointJ.Until(() => hub.CrewMessages.Count(r => r.Message.Kind == "attempt_finished") >= 3);
        Check(hub.CrewMessages.Any(r => r.Message.TaskId == task && r.Text.Contains("Only the two selected")), "task exchange reaches the recorded originating instruction");
        Check(hub.CrewConversationScopeIndex == 1 && hub.CrewMessages.Any(r => r.Message.SourceRole == null && r.Message.RecipientRoles == null), "whole-task exchange retains older unattributed activity");
        Check(hub.CrewMessages.Count(r => r.Message.Kind == "attempt_finished" && r.Message.SourceRole == "planner") == 2, "older empty-ID planner events recover attribution from the exact persisted finish command");
        hub.SelectCrewRecipient("planner");
        await hub.PollAsync();
        Check(hub.CrewConversationScopeIndex == 0 && hub.CrewMessages.Any(r => r.HasInteractiveChart && r.Message.SourceRole == "planner") &&
            hub.CrewMessages.All(r => r.Message.SourceRole == "planner" || r.Message.RecipientRoles?.Contains("planner") == true) && hub.CrewAttempts.All(a => a.A.Role == "planner"),
            "direct planner view excludes builder replies and charts even when both roles use the same model");
        hub.SelectCrewRecipient("builder");
        Check(hub.CrewMessages.Any(r => r.HasInteractiveChart && r.Message.SourceRole == "builder") && hub.CrewMessages.All(r => r.Message.SourceRole == "builder" || r.Message.RecipientRoles?.Contains("builder") == true),
            "changing direct recipient immediately shows only its persisted role and addressed instructions");
        hub.SelectCrewRecipient("everyone");
        Check(hub.CrewConversationScopeIndex == 1 && hub.CrewMessages.Any(r => r.Message.SourceRole == "planner") && hub.CrewMessages.Any(r => r.Message.SourceRole == "builder"), "Everyone restores the shared exchange with both roles");
        hub.OpenCrewExchange(other);
        Check(hub.SelectedTask?.Id == other && hub.CrewMessages.All(r => r.Message.TaskId == other), "handoff navigation scopes messages to the chosen task");
        hub.SelectCrewRecipients(["planner", "reviewer"]);
        hub.OpenCrewExchange(task);
        hub.InstructionText = "Planner and reviewer only; omit the builder.";
        await hub.PreviewInstructionCommand.RunAsync();
        Check(!hub.CrewPackets.Contains("builder ·"), "nonadjacent role preview excludes the middle recipient");
        string packetBeforeScope = hub.CrewPackets;
        hub.CrewConversationScopeIndex = 0;
        hub.CrewConversationScopeIndex = 1;
        Check(hub.HasInstructionPreview && hub.CrewPackets == packetBeforeScope && hub.InstructionText == "Planner and reviewer only; omit the builder." && hub.CrewRecipients.Where(r => r.Selected).Select(r => r.Role).SequenceEqual(new[] { "planner", "reviewer" }),
            "viewing Whole task changes no draft, recipients or preview bindings");
        await hub.PollAsync();
        Check(hub.HasInstructionPreview && hub.InstructionText == "Planner and reviewer only; omit the builder." && hub.CrewRecipients.Where(r => r.Selected).Select(r => r.Role).SequenceEqual(new[] { "planner", "reviewer" }), "live overview refresh preserves the explicit subset, draft and preview");
        await hub.SendInstructionCommand.RunAsync();
        await CheckpointJ.Until(() => RunEngine.ForTask(b.Db, task).Count >= 4);
        var subsetAttempts = RunEngine.ForTask(b.Db, task);
        Check(subsetAttempts.Count(a => a.Role == "builder") == 1 && subsetAttempts.Count(a => a.Role == "planner") == 2 && subsetAttempts.Count(a => a.Role == "reviewer") == 1, "nonadjacent planner and reviewer dispatch sends nothing new to the builder");
        await CheckpointJ.Until(() => RunEngine.ForTask(b.Db, task).All(a => !a.Active));
        hub.SelectCrewRecipient("builder");
        hub.InstructionText = "Private builder followup.";
        await hub.PreviewInstructionCommand.RunAsync();
        await hub.SendInstructionCommand.RunAsync();
        await CheckpointJ.Until(() => RunEngine.ForTask(b.Db, task).Count == 5 && RunEngine.ForTask(b.Db, task).All(a => !a.Active));
        await hub.PollAsync();
        Check(hub.CrewMessages.Any(r => r.Message.RecipientRoles?.SequenceEqual(new[] { "builder" }) == true && r.Text.Contains("Private builder followup")), "direct owner instruction carries persisted recipient attribution");
        hub.SelectCrewRecipient("planner");
        Check(!hub.CrewMessages.Any(r => r.Text.Contains("Private builder followup")), "another direct role never displays the builder-only instruction");
        hub.OpenCrewExchange(task);
        Check(hub.CrewConversationScopeIndex == 1 && hub.CrewMessages.Any(r => r.Text.Contains("Private builder followup")), "explicit handoff navigation restores the entire selected task exchange");
        hub.SelectCrewRecipients(["planner", "reviewer"]);
        hub.InstructionText = "Persist this exact subset.";
        var again = MakeHub();
        await again.OpenAsync(b.Db, "One");
        await again.ShowTeamCommand.RunAsync();
        Check(again.CrewRecipients.Where(r => r.Selected).Select(r => r.Role).SequenceEqual(new[] { "planner", "reviewer" }), "reopening preserves a nonadjacent recipient subset");
        var two = await b.W.CreateWorkspaceAsync(Path.Combine(folder, "two"), "Two");
        await again.OpenAsync(two.DatabasePath, "Two");
        Check(again.InstructionText.Length == 0 && !again.HasInstructionPreview && again.CrewMessages.Count == 0, "workspace switch clears the old draft preview and exchange");
        await again.OpenAsync(b.Db, "One");
        await again.ShowTeamCommand.RunAsync();
        Check(again.InstructionText == "Persist this exact subset." && again.CrewRecipients.Where(r => r.Selected).Select(r => r.Role).SequenceEqual(new[] { "planner", "reviewer" }), "returning restores only the owning workspace draft and subset");
    }
}
