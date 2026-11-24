using System.Text;
using LocalMind.AgentHub;
using LocalMind.AgentHub.Core;

internal static class SalesPlotChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    public static async Task Run(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        byte[] csv = Encoding.UTF8.GetBytes("Department,Net USD\nHardware,12.340000\nSoftware,-4.125\nHardware,-2\nZero,0\n");
        await b.W.ImportSalesAsync(b.Db, Guid.NewGuid().ToString("N"), b.Project, "departments.csv", csv, columns: new("A1", "B1"));
        var hub = CheckpointK.NewHub(b.W, Path.Combine(folder, "layouts"));
        await hub.OpenAsync(b.Db, "Atlas");
        await hub.OpenDeliverableAsync(hub.Deliverables.Single().TaskId);
        await CheckpointJ.Until(() => hub.SalesRows.Count == 3);
        Check(hub.DashboardTitle == "Net USD by Department" && hub.ChartAutomationName.StartsWith("Net USD by Department"),
            "chart headings preserve the actual mapped column names and case");
        Check(hub.SalesPlotVisible && !hub.SalesBarsVisible, "an imported deliverable opens with selectable points");
        Check(!hub.HasSourceRowsChart && !hub.OpenSourceRowsChartCommand.CanExecute(null), "source-row chart waits for a selected figure");
        ChartArtifact? openedRows = null;
        hub.OpenChartWindow = chart => openedRows = chart;
        var hardware = hub.SalesRows.Single(r => r.Region == "Hardware");
        hub.SelectedSalesRow = hardware;
        await hub.OpenSourceRowsChartCommand.RunAsync();
        Check(hub.HasSourceRowsChart && openedRows?.Points.Select(p => p.Label).SequenceEqual(["B2", "B4"]) == true && hub.SalesAnswers.Count == 0,
            "source-row command opens only the selected group's amount cells without requiring or inventing an analyst answer");
        Check(hardware.ExactValue == "10.34" && hub.SourceTable[0].Amount == "12.340000", "exact totals remove insignificant zeros while source values preserve original precision");
        hub.SelectedSourceRow = hub.SourceTable[0];
        hub.SalesQuestion = "Which row contributed most?";
        foreach (string mode in hub.SalesChartModes)
        {
            hub.SalesChartMode = mode;
            Check(hub.SelectedSalesRow == hardware && hub.SelectedSourceRow?.Address == "B2" && hub.SalesQuestion == "Which row contributed most?",
                mode + " keeps the selected figure, source row and analyst draft");
        }
        Check(hub.SalesChartCaption.Contains("not a time trend") && hub.SalesChartCaption.Contains("alphabetical"), "connected categories disclose their ordering and do not claim a date trend");
        hub.SelectedSalesRow = hub.SalesRows.Single(r => r.Region == "Software");
        Check(hub.SourceTable.Single().Address == "B3" && hub.SelectedSourceRow == null && hub.SalesQuestion == "" && hub.SelectedFigureValue == "≈ -4.13",
            "selecting another point moves source and analyst context together while preserving signed precision");
        hub.SalesChartMode = "invented";
        Check(hub.SalesChartMode == "Connected comparison", "unknown chart modes cannot hide both chart views");
        var task = hub.SelectedTask!;
        var packet = Handoff.Build(b.Db, b.Project, task.Id, "builder", instruction: "Show a chart of the supplied amounts.");
        Check(packet.Sections.Any(s => s.Heading == ChartInstructions.Heading) && packet.Text.Contains("Never invent missing amounts"), "a chart request includes the supported JSON contract and evidence constraints in its budgeted packet");
        var ordinary = Handoff.Build(b.Db, b.Project, task.Id, "planner", instruction: "Summarize the supplied amounts.");
        Check(!ordinary.Sections.Any(s => s.Heading == ChartInstructions.Heading) && !ordinary.Text.Contains("Show a chart of the supplied amounts."), "an ordinary instruction receives neither the chart contract nor another recipient's private request");

        // The importer permits 1,000 groups. The native plot must never create one control per workbook group.
        var large = new StringBuilder("Department,Net USD\n");
        for (int i = 0; i < SalesData.MaxRegions; i++) large.Append($"Group {i:D4},{i - 500}\n");
        await b.W.ImportSalesAsync(b.Db, Guid.NewGuid().ToString("N"), b.Project, "large.csv", Encoding.UTF8.GetBytes(large.ToString()), columns: new("A1", "B1"));
        await hub.RefreshCommand.RunAsync();
        await hub.OpenDeliverableAsync(hub.Deliverables.Single(d => d.Name == "large.csv").TaskId);
        await CheckpointJ.Until(() => hub.SalesRows.Count == SalesData.MaxRegions);
        Check(hub.SalesPlotRows.Count == HubViewModel.SalesPlotPageSize && hub.SalesPlotPageLabel.Contains("of 1000") && hub.SalesPlotHasNext,
            "the largest accepted workbook renders only a bounded page and discloses the full group count");
        hub.SelectedSalesRow = hub.SalesRows[^1];
        Check(hub.SalesPlotRows.Contains(hub.SelectedSalesRow) && !hub.SalesPlotHasNext && hub.SourceTable.Single().Address == "B1001",
            "selecting the final group reveals its page and the correct source cell");
        hub.SetSalesPlotPage(0);
        Check(hub.SelectedSalesRow == hub.SalesRows[^1] && hub.SourceTable.Single().Address == "B1001" && hub.SalesPlotRows.Count <= HubViewModel.SalesPlotPageSize,
            "paging through a large plot keeps the analyst and selected source context unchanged");
        hub.SelectedSalesRow = hub.SalesRows[12];
        Check(hub.SalesPlotPage == 1 && hub.SalesPlotRows[0] == hub.SelectedSalesRow, "moving across a page boundary reveals the newly selected point");
        const decimal precise = 9007199254740993.125m;
        var sourceRow = new SalesRow(2, "A2", "Desk", "B2", "9007199254740993.12500", precise);
        var report = new SalesReport("precise.xlsx", "XLSX", "Orders", "test", 0,
            [new SalesTotal("Desk", precise, [sourceRow])], precise, 1, 0, "A1", "B1", "Department", "Net USD");
        var artifact = ChartArtifact.FromSheet(new SalesView("out", "task", "project", 7, report, null, []), "Desk");
        Check(artifact.Title == "Net USD by Department" && artifact.Points[0].Exact == "9007199254740993.125" &&
              artifact.Points[0].Rows![0] == new ArtifactCell("Orders!B2", "9007199254740993.12500"),
            "React projection retains decimal totals and original cell precision independently of approximate plot coordinates");
        const string chartBlock = "``` chart\n{\"type\":\"line\",\"title\":\"Provided values\",\"points\":[{\"label\":\"A\",\"value\":1}]}\n```";
        Check(HubViewModel.HasMessageChart(chartBlock) && !HubViewModel.HasMessageChart(chartBlock + "\n```js\nalert(1)\n```"),
            "message chart entry points use the same fence parsing and unsupported-content refusal as the renderer");
        var preview = new ChartMessagePreview("Before the chart.\n" + chartBlock + "\nAfter the chart.");
        Check(preview.Excerpt == "Before the chart.\nAfter the chart." && preview.Chart?.Title == "Provided values",
            "chart attachments show surrounding prose without leaking raw chart JSON into the excerpt");
        const string invalidChart = "Keep this original.\n```chart\n[]\n```";
        Check(new ChartMessagePreview(invalidChart).Excerpt == invalidChart && new ChartMessagePreview(invalidChart).Chart == null,
            "invalid chart replies remain unchanged rather than becoming fabricated attachments");
        var signedPreview = new ChartMessagePreview("```chart\n{\"type\":\"bar\",\"points\":[{\"label\":\"refund\",\"value\":-2},{\"label\":\"zero\",\"value\":0},{\"label\":\"sale\",\"value\":6}]}\n```");
        Check(signedPreview.Marks[0].Y > signedPreview.Zero && signedPreview.Marks[1].Y == signedPreview.Zero && signedPreview.Marks[2].Y < signedPreview.Zero,
            "attachment marks place negative and positive amounts on opposite sides of the zero baseline");
        var zeroPreview = new ChartMessagePreview("```chart\n{\"type\":\"line\",\"points\":[{\"label\":\"zero\",\"value\":0}]}\n```");
        Check(zeroPreview.Zero == .5 && zeroPreview.Marks.Single().Y == .5,
            "all-zero and single-point chart attachments use finite centered marks");
        var rowReport = SalesData.Analyze("contributions.csv", Encoding.UTF8.GetBytes("Country,Sales\nFrance,120\nFrance,-18.50\nFrance,43.25\nGermany,999\n"), new("A1", "B1"));
        var rowArtifact = ChartArtifact.FromRows(new SalesView("rows-output", "task", "project", 9, rowReport, null, []), "France");
        Check(rowArtifact.Kind == "bar" && rowArtifact.Title == "Sales contributions · France" && rowArtifact.Measure == "Sales per source row" && rowArtifact.Context.Contains("revision 9") &&
              rowArtifact.Points.Select(p => p.Label).SequenceEqual(["B2", "B3", "B4"]) && rowArtifact.Points.Select(p => p.Value).SequenceEqual([120, -18.5, 43.25]),
            "source contribution chart plots B2 120, B3 -18.50, B4 43.25 in real row order with the saved revision");
        Check(rowArtifact.Points.Select(p => p.Exact).SequenceEqual(["120", "-18.5", "43.25"]) &&
              rowArtifact.Points.All(p => p.Rows!.Count == 1 && p.Rows[0].Cell == p.Label) && rowArtifact.Points[1].Rows![0].Amount == "-18.50",
            "each contribution retains exact numeric text and one original amount cell, with no group-label cells or other groups counted");
        bool wrongGroupRefused = false;
        try { ChartArtifact.FromRows(new SalesView("rows-output", "task", "project", 9, rowReport, null, []), "Missing"); }
        catch (ArgumentException) { wrongGroupRefused = true; }
        Check(wrongGroupRefused, "a group outside the saved revision cannot produce a source contribution chart");
    }
}
