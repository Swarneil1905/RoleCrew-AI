using LocalMind.AgentHub;
using LocalMind.AgentHub.Core;
using LocalMind.AgentHub.Controls;
using Microsoft.Data.Sqlite;

internal static class CrewFlowChecks
{
    public static async Task Run(string folder)
    {
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "crew-flow-" + Guid.NewGuid().ToString("N") + ".db");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file }.ToString()))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE tasks(id TEXT,title TEXT,project_id TEXT);
                CREATE TABLE attempts(id TEXT,project_id TEXT,task_id TEXT,role TEXT,requested_model TEXT,provider TEXT,status TEXT,created_at TEXT,sent_at TEXT,steps INTEGER);
                CREATE TABLE outputs(id TEXT,task_id TEXT,author_role TEXT,revision INTEGER,run_id TEXT);
                CREATE TABLE reviews(id TEXT,output_id TEXT,reviewer_role TEXT,created_at TEXT,recommendation TEXT,run_id TEXT);
                CREATE TABLE runs(id TEXT,task_id TEXT,role TEXT);
                INSERT INTO tasks VALUES('one','First task','p'),('two','Second task','p'),('other','Other project','other');
                INSERT INTO attempts VALUES('active','p','one','builder','actual-model','ollama','streaming','2026-01-01','2026-01-01',2),
                  ('newer','p','two','builder','other-model','openai','completed','2026-01-02','2026-01-02',3),
                  ('excluded','other','other','reviewer','private-model','openai','streaming','2026-01-03','2026-01-03',1);
                INSERT INTO outputs(id,task_id,author_role,revision) VALUES('out','one','builder',4),('outside','other','planner',1);
                INSERT INTO reviews(id,output_id,reviewer_role,created_at,recommendation) VALUES('review','out','reviewer','2026-01-03','approve_recommended'),('excluded','outside','builder','2026-01-04','changes_recommended');
                """;
            cmd.ExecuteNonQuery();
        }
        var snapshot = CrewFlowReader.Read(file, "p");
        Check(snapshot.Work.Count == 1 && snapshot.Work[0] is { TaskId: "one", Status: "streaming", Model: "actual-model", Sent: true },
            "flow prioritizes an active attempt across project tasks and excludes another project");
        Check(snapshot.Exchanges.Count == 1 && snapshot.Exchanges[0] is { Source: "builder", Target: "reviewer", TaskId: "one" }
              && snapshot.Exchanges[0].Label.Contains("revision 4"), "flow uses recorded output/review authors and revision for an actual handoff");
        Check(snapshot.Exchanges[0] is { TaskTitle: "First task", Revision: 4, Result: "Approval recommended", Participants: "Builder → Reviewer" }
              && snapshot.Exchanges[0].Detail == "Revision 4 · Approval recommended · Builder → Reviewer",
            "handoff row derives its compact task, revision, result and role labels from persisted columns");
        var empty = CrewFlowReader.Read(file, "missing");
        Check(empty.Work.Count == 0 && empty.Exchanges.Count == 0, "flow does not synthesize activity for an empty project");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file }.ToString()))
        {
            db.Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE outputs SET author_role='builder · qwen2.5:1.5b (Ollama on this computer)' WHERE id='out'; UPDATE reviews SET reviewer_role='reviewer · gemma3:4b (Ollama on this computer)' WHERE id='review'";
            cmd.ExecuteNonQuery();
            var real = CrewFlowReader.Read(file, "p").Exchanges.Single();
            Check(real.Source == "builder" && real.Target == "reviewer" && real.Label.Contains("qwen2.5:1.5b") && real.Label.Contains("gemma3:4b"),
                "historical real provider labels retain their text while resolving exact role prefixes for graph edges");
            Check(!real.Detail.Contains("Ollama") && !real.Detail.Contains("qwen") && real.AutomationName.Contains(real.Label),
                "compact handoff copy avoids repeating full provider identities while its accessible name preserves complete provenance");
            cmd.CommandText = "INSERT INTO runs VALUES('build-run','one','builder'),('review-run','one','reviewer'); UPDATE outputs SET run_id='build-run',author_role='Custom author label' WHERE id='out'; UPDATE reviews SET run_id='review-run',reviewer_role='Custom reviewer label' WHERE id='review'";
            cmd.ExecuteNonQuery();
            var trusted = CrewFlowReader.Read(file, "p").Exchanges.Single();
            Check(trusted.Source == "builder" && trusted.Target == "reviewer" && trusted.Label.Contains("Custom author label"),
                "matching persisted run roles determine edges independently of display labels");
            cmd.CommandText = "UPDATE outputs SET run_id=NULL,author_role='Unrecorded author' WHERE id='out'";
            cmd.ExecuteNonQuery();
            var unknown = CrewFlowReader.Read(file, "p").Exchanges.Single();
            Check(unknown.Source == "" && unknown.Participants == "Author → Reviewer", "unknown authors cannot manufacture a graph role");
            cmd.CommandText = "WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM n WHERE x<20) INSERT INTO reviews(id,output_id,reviewer_role,created_at,recommendation) SELECT 'review-'||x,'out','reviewer','2026-02-01','changes_recommended' FROM n";
            cmd.ExecuteNonQuery();
        }
        Check(CrewFlowReader.Read(file, "p").Exchanges.Count == 12, "flow bounds the recorded review history");
        Check(CrewFlowReader.Read(file, "p").Exchanges.All(e => e.Result == "Changes recommended"), "review recommendations remain distinct from owner acceptance in compact handoff rows");
        var hub = new HubViewModel();
        hub.SetCrewHomeWidth(1100);
        Check(hub.CrewFlowPaneVisible && hub.CrewConversationVisible && hub.CrewConversationColumn == 1,
            "wide crew workspace shows flow beside its conversation");
        Check(hub.CrewHomeTabIndex == 0, "native project selector starts on the actual agent-flow pane");
        hub.CrewHomeTabIndex = 1;
        Check(hub.CrewConversationTab && !hub.CrewFlowPaneVisible && !hub.CrewBriefPaneVisible && hub.CrewConversationColumn == 0,
            "native conversation-tab selection routes the existing conversation to the main pane");
        hub.CrewHomeTabIndex = 2;
        Check(hub.CrewBriefPaneVisible && !hub.CrewFlowPaneVisible && hub.CrewConversationVisible && hub.CrewConversationColumn == 1,
            "native brief-tab selection preserves the wide conversation split without duplicating content");
        hub.CrewHomeTabIndex = -1;
        Check(hub.CrewHomeTabIndex == 2 && hub.CrewBriefPaneVisible, "a transient empty native selection cannot clear the selected project panel");
        hub.OpenCrewConversation();
        hub.CrewHomeTab = "flow";
        hub.SetCrewHomeWidth(650);
        Check(hub.CrewFlowPaneVisible && !hub.CrewConversationVisible, "narrow crew workspace gives the graph its own pane");
        hub.SelectCrewRecipient("builder");
        Check(hub.IsCrewFlowRecipient("builder") && !hub.IsCrewFlowRecipient("reviewer"), "flow highlight follows the actual single composer recipient");
        hub.SelectCrewRecipient("everyone");
        Check(new[] { "planner", "builder", "reviewer" }.All(hub.IsCrewFlowRecipient), "flow highlights every real recipient when everyone is selected");
        hub.SelectCrewRecipient("builder");
        hub.RevealCrewConversation();
        Check(hub.CrewConversationTab && hub.CrewConversationColumn == 0 && hub.SelectedTask == null && !hub.HasInstructionPreview,
            "selecting a role on a narrow flow opens conversation without selecting a task or preparing dispatch");
        Check(hub.CrewHomeTabIndex == 1, "programmatic narrow conversation navigation updates the native selector's selected item");
        hub.CrewHomeTab = "brief";
        hub.ShowBoardCommand.Execute(null);
        hub.SelectCrewRecipient("reviewer");
        hub.RevealCrewConversation();
        Check(hub.BoardVisible && hub.CrewBriefPaneVisible, "changing a recipient from another view does not navigate away");
        Check(hub.IsCrewFlowRecipient("reviewer") && !hub.IsCrewFlowRecipient("builder"), "flow selection follows recipient changes made outside the flow");
        Check(hub.CrewFlowEmptyReviews == "No recorded reviews in this project.", "empty review copy does not claim the team is unconfigured or work has not started");
        var lead = new Avalonia.Rect(152, 64, 248, 120);
        var member = new Avalonia.Rect(300, 222, 248, 120);
        var down = CrewFlowRouting.Review(lead, member);
        Check(down.Start.Y == lead.Bottom && down.End.Y == member.Top && down.Middle.Y - 12 >= lead.Bottom && down.Middle.Y + 12 <= member.Top,
            "cross-row review edges use facing boundaries and place their keyboard action in the clear row gap");
        var up = CrewFlowRouting.Review(member, lead);
        Check(up.Start.Y == member.Top && up.End.Y == lead.Bottom, "reverse review edges enter the upper card from its bottom boundary");
        var same = CrewFlowRouting.Review(new Avalonia.Rect(4, 222, 248, 120), member);
        Check(same.Start.Y == 222 && same.End.Y == 222 && same.Middle.Y - 12 >= lead.Bottom && same.Middle.Y + 12 <= 222,
            "same-row review edges and their actions fit above the cards inside the compact viewport");
        await RoleContext(Path.Combine(folder, "role-context-" + Guid.NewGuid().ToString("N")));
    }
    private static async Task RoleContext(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        await CheckpointI.LocalTeam(b);
        await b.W.SetProjectSettingsAsync(b.Db, Guid.NewGuid().ToString("N"), b.Settings with { AutoReview = false });
        string recorded = b.Task("Recorded builder task", "Write a short draft");
        string explicitTask = b.Task("Owner's chosen context", "Separate work");
        await b.Settled((await b.W.DispatchAsync(b.Db, Guid.NewGuid().ToString("N"), recorded, "builder")).Id);
        var hub = CheckpointK.NewHub(b.W, Path.Combine(folder, "layouts"));
        await hub.OpenAsync(b.Db, "Atlas");
        await hub.ShowTeamCommand.RunAsync();
        await hub.RefreshCrewFlowAsync();
        int flowNotifications = 0;
        hub.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(HubViewModel.CrewFlowRoles) or nameof(HubViewModel.CrewFlowExchanges) or nameof(HubViewModel.CrewFlowScope)) flowNotifications++; };
        await hub.RefreshCrewFlowAsync();
        Check(flowNotifications == 0, "an unchanged project refresh preserves roster accessibility identity without republishing loading state");
        hub.SelectedTask = null;
        int count = hub.Tasks.Count;
        int attempts = RunEngine.ForTask(b.Db, recorded).Count;
        hub.SelectCrewFlowRecipient("builder");
        Check(hub.SelectedTask?.Id == recorded && hub.CrewScope.Contains("Recorded builder task") && hub.IsCrewFlowRecipient("builder"),
            "role click adopts its actual latest task when no explicit task is selected and names that context");
        Check(hub.Tasks.Count == count && RunEngine.ForTask(b.Db, recorded).Count == attempts && !hub.HasInstructionPreview,
            "role click neither creates a task nor dispatches or previews a request");
        hub.SelectedTask = hub.Tasks.Single(t => t.Id == explicitTask);
        hub.SelectCrewFlowRecipient("builder");
        Check(hub.SelectedTask.Id == explicitTask, "role click preserves the owner's explicitly selected task");
        hub.SelectedTask = null;
        hub.SelectCrewFlowRecipient("planner");
        Check(hub.SelectedTask == null && hub.Tasks.Count == count, "a role with no recorded task leaves context empty without inventing work");
        hub.SelectCrewRecipient("builder");
        Check(hub.SelectedTask == null, "changing composer recipients alone does not silently choose a task");
        await hub.PollAsync();
        Check(!hub.CrewFlowHasDecision && hub.CrewFlowDecisionCount == 0, "flow omits the decision action when the real project inbox is empty");
        byte[] csv = System.Text.Encoding.UTF8.GetBytes("Country,Sales\nFrance,12\n");
        await b.W.ImportSalesAsync(b.Db, Guid.NewGuid().ToString("N"), b.Project, "first.csv", csv, columns: new("A1", "B1"));
        await hub.RefreshCommand.RunAsync();
        await hub.PollAsync();
        Check(hub.CrewFlowHasDecision && hub.CrewFlowDecisionLabel == "1 awaiting your decision" && hub.CrewFlowExchanges.Count == 0,
            "pending owner decisions are counted independently of recorded agent reviews");
        string pendingTask = hub.ProjectReviews.Single().Item.TaskId;
        await hub.OpenCrewFlowDecisionsAsync();
        Check(hub.SelectedTask?.Id == pendingTask && hub.CrewFlowDecisionCount == 1,
            "one pending decision opens its actual task revision without accepting it");
        await b.W.ImportSalesAsync(b.Db, Guid.NewGuid().ToString("N"), b.Project, "second.csv", csv, columns: new("A1", "B1"));
        await hub.PollAsync();
        Check(hub.CrewFlowDecisionLabel == "2 awaiting your decision", "the flow decision action reflects both pending workbook revisions");
        await hub.OpenCrewFlowDecisionsAsync();
        Check(hub.InboxVisible && hub.CrewFlowDecisionCount == 2, "multiple pending decisions open the review inbox without accepting anything");
    }
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }
}
