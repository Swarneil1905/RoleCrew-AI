using System.Text;
using LocalMind.AgentHub;
using LocalMind.AgentHub.Core;

/// <summary>Day 11: the dashboard as a document. A source table with addresses, a citation that selects its row, the explorer's deliverables, and panel layout that survives a restart.</summary>
internal static class CheckpointW
{
    private static string Id() => Guid.NewGuid().ToString("N");
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    public static async Task Run(string folder)
    {
        CheckLayoutRecovery(Path.Combine(folder, "layout-recovery"));
        await using var b = await CheckpointI.NewBench(folder);
        byte[] csv = Encoding.UTF8.GetBytes("Country,Sales\nFrance,120.50\nGermany,1017338\nFrance,-20\nGermany,13815\nSpain,-50\n");
        var imported = await b.W.ImportSalesAsync(b.Db, Id(), b.Project, "ledger.csv", csv, columns: new("A1", "B1"));
        string layouts = Path.Combine(folder, "layouts");
        var hub = CheckpointK.NewHub(b.W, layouts);
        string? copied = null;
        hub.Clipboard = text => { copied = text; return Task.CompletedTask; };
        await hub.OpenAsync(b.Db, "Atlas");

        Check(hub.HasDeliverables && hub.Deliverables.Single() is { Name: "ledger.csv", Accepted: false } && hub.Tasks.Single(t => t.IsDeliverable).DeliverableDecision.Contains("waiting for your decision"),
              "the explorer lists the imported workbook by its file name and the board card names the decision still owed");
        await hub.OpenDeliverableAsync(hub.Deliverables[0].TaskId);
        await CheckpointJ.Until(() => hub.SalesRows.Count == 3);
        Check(hub.DashboardFocused && hub.SelectedDeliverable?.TaskId == hub.Deliverables[0].TaskId && !hub.BoardVisible && !hub.InspectorVisible,
              "choosing a deliverable opens its saved revision in the dashboard with the explorer entry selected");
        await CheckpointJ.Until(() => hub.CanDecide);
        Check(hub.DashboardTitle == "Sales by Country" && hub.DashboardRevision == "Revision 1" && hub.DashboardState == "Waiting for your decision" && hub.DashboardPending,
              "one header names the workbook, revision and review state");

        Check(hub.SourceTable.Count == 0 && hub.SelectedSourceRow == null, "no source rows are listed until a country is selected");
        hub.SelectedSalesRow = hub.SalesRows.Single(r => r.Region == "Germany");
        Check(hub.SourceTable.Count == 2 && hub.SourceTable.Select(r => r.Address).SequenceEqual(["B3", "B5"]) && hub.SourceTable.All(r => r.Group == "Germany"),
              "a CSV table uses plain cell addresses, never a sheet name, and lists only the selected country's rows");
        Check(hub.SourceHeading == "Source rows · Germany · 2 rows" && hub.SourceRegionHeader == "Country" && hub.SourceRevenueHeader == "Sales", "the table names its columns after the file's own headers");

        var report = SalesData.Open(b.Db, imported.Id).Report!;
        var check = SalesData.CheckReply(report, "Germany", "The biggest is B3 = 1017338, then B5 = 13,000.").Cells;
        Check(check.Select(c => c.Cell).SequenceEqual(["B3", "B5"]) && check[0].State == SalesCheck.Matches && check[1].State == SalesCheck.Differs,
              "a checked citation carries the address of the cell it names");

        Check(hub.RevealSourceRow(check[0].Cell) && hub.SelectedSourceRow?.Address == "B3", "activating a citation selects its row in the source table");
        Check(!hub.RevealSourceRow("B2") && hub.SelectedSourceRow?.Address == "B3" && hub.SalesAskStatus.Contains("B2 is not one of the Germany rows"),
              "a citation for another country's cell says so and leaves the selection where it was");
        hub.SelectedSourceRow = hub.SourceTable[1];
        await hub.CopySourceRowCommand.RunAsync();
        Check(copied == "B5\t13815", "copying returns the selected row's address and the amount as the file wrote it");

        hub.SelectedSalesRow = hub.SalesRows.Single(r => r.Region == "France");
        Check(hub.SelectedSourceRow == null && hub.SourceTable.Count == 2, "changing the country clears the selected row and shows that country's rows");
        var france = hub.SalesRows.Single(r => r.Region == "France");
        var spain = hub.SalesRows.Single(r => r.Region == "Spain");
        Check(france.Total.Total == 100.5m && spain.Total.Total == -50 && spain.BarLeft < spain.Zero && spain.BarLeft >= 0 && spain.BarLeft + spain.BarWidth == spain.Zero,
              "a country with a net refund draws left of the zero axis while the others draw right of it");

        // Panels: the analyst and the explorer keep their state across a restart.
        Check(hub.AnalystOpen && hub.AnalystBeside && hub.AnalystColumn.Value == 400, "the analyst opens beside the document at its default width");
        hub.AnalystColumn = new(520);
        await hub.RefreshCommand.RunAsync();
        Check(hub.AnalystColumn.Value == 520, "refreshing the same workspace preserves an unsaved panel resize");
        await hub.ToggleAnalystCommand.RunAsync();
        Check(!hub.AnalystOpen && hub.AnalystColumn.Value == 0 && hub.SelectedSalesRow?.Region == "France", "hiding the analyst gives the document the width and keeps the selected country");
        await hub.ToggleAnalystCommand.RunAsync();
        Check(hub.AnalystOpen && hub.AnalystColumn.Value == 520 && hub.SelectedSalesRow?.Region == "France", "reopening it restores its width and the same selected country");
        await hub.ToggleAnalystCommand.RunAsync();
        await hub.ToggleProjectsCommand.RunAsync();
        Check(!hub.ProjectsVisible && hub.RailVisible && hub.ProjectsColumn.Value == 56, "collapsing the explorer leaves an icon rail");

        var again = CheckpointK.NewHub(b.W, layouts);
        await again.OpenAsync(b.Db, "Atlas");
        Check(!again.AnalystOpen && again.AnalystWidth == 520 && !again.ProjectsVisible && again.RailVisible, "a restart restores the hidden analyst, its width and the collapsed explorer");

        // Narrow: the analyst becomes a detail view with a way back.
        await hub.OpenDeliverableAsync(hub.Deliverables[0].TaskId);
        hub.SetWidth(700);
        Check(hub.DashboardFocused && hub.DocumentVisible && !hub.AnalystBeside && !hub.AnalystOpen, "a narrow window shows the document first");
        await hub.ToggleAnalystCommand.RunAsync();
        Check(hub.AnalystOpen && !hub.DocumentVisible, "the analyst replaces the document on request at narrow width");
        await hub.ToggleAnalystCommand.RunAsync();
        Check(!hub.AnalystOpen && hub.DocumentVisible, "and one action goes back to the document");
        hub.SetWidth(1280);

        // Task details and history stay one action away.
        await hub.DashboardSizeCommand.RunAsync();
        Check(!hub.DashboardFocused && hub.BoardVisible && hub.SelectedTask?.Id == hub.Deliverables[0].TaskId, "the header's task-details route returns to the board with the same task selected");
    }

    private static void CheckLayoutRecovery(string folder)
    {
        var store = new LayoutStore(folder);
        var old = new SavedLayout(AnalystWidth: 520, AnalystOpen: false, ProjectsOpen: true);
        var latest = old with { ProjectsOpen = false };
        string target = Path.Combine(folder, "layout-recovery.json"), pending = target + ".tmp";
        store.Save("recovery", old);
        if (OperatingSystem.IsWindows())
        {
            // Reproduce the failed final replacement: another reader has not shared deletion.
            using (var held = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read))
                store.Save("recovery", latest);
            Check(File.Exists(pending), "a blocked Windows replacement retains a complete pending layout");
        }
        else File.WriteAllText(pending, System.Text.Json.JsonSerializer.Serialize(latest));
        File.SetLastWriteTimeUtc(pending, File.GetLastWriteTimeUtc(target).AddSeconds(1));
        Check(new LayoutStore(folder).Load("recovery") == latest && !File.Exists(pending),
            "a reopened layout store recovers and commits the latest interrupted save");
        File.WriteAllText(pending, System.Text.Json.JsonSerializer.Serialize(old));
        File.SetLastWriteTimeUtc(pending, File.GetLastWriteTimeUtc(target).AddSeconds(-1));
        Check(store.Load("recovery") == latest, "an older temporary layout cannot replace newer saved preferences");
        Check(store.Delete("recovery") && !File.Exists(target) && !File.Exists(pending) && store.Load("recovery") == null,
            "deleting preferences removes pending recovery data and cannot resurrect an older layout");
    }
}
