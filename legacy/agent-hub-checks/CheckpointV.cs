using System.Text;
using LocalMind.AgentHub;
using LocalMind.AgentHub.Core;

internal static class CheckpointV
{
    private static string Id() => Guid.NewGuid().ToString("N");
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    public static async Task Run(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        string model = "", packet = "";
        await CheckpointI.LocalTeam(b, answer: r =>
        {
            (model, packet) = (r.Model, r.Packet);
            return CheckpointI.Text(r, "Reconcile returns | builder | Verify B2 against the subtotal");
        });
        var single = new SalesRow(2, "A2", "UK", "B2", "23505340.8199999999915", 23505340.8199999999915m);
        var precise = new SalesFigureRow(new("UK", single.Revenue, [single]), 1, 0, 1, 0);
        Check(precise.Value == "≈ 23,505,340.82" && precise.ExactValue == single.RevenueText, "a rounded chart label keeps the full spreadsheet precision available in the trace");
        var brief = new ProjectBrief("Explain returns.", "reviewer", "Planner note", "Builder note", "Reviewer note",
            ReviewerTitle: "Sales analyst");
        string id = Id();
        var saved = await b.W.SaveProjectBriefAsync(b.Db, id, b.Project, brief);
        var repeated = await b.W.SaveProjectBriefAsync(b.Db, id, b.Project, brief);
        Check(!saved.Duplicate && repeated.Duplicate && repeated.Id == saved.Id && repeated.Seq == saved.Seq && Team.Read(b.Db, b.Project).Brief == (brief with { Revision = 1 }),
              "a retried setup save stores the brief, lead, custom role name and private notes once");
        var stale = await CheckpointJ.Refused(() => b.W.SaveProjectBriefAsync(b.Db, Id(), b.Project, brief with { Request = "Older edit" }));
        Check(stale.Code == "stale_brief", "a stale setup dialog cannot overwrite a newer brief");
        var invalid = await CheckpointJ.Refused(() => b.W.SaveProjectBriefAsync(b.Db, Id(), b.Project, brief with { LeadRole = "unknown" }));
        Check(invalid.Code == "invalid_brief", "the worker refuses a lead outside this team's assigned roles");

        string task = b.Task("Build the dashboard");
        string follow = b.Task("Publish the dashboard");
        await b.W.AddDependencyAsync(b.Db, Id(), follow, task, 0);
        var preview = await b.W.PreviewDispatchAsync(b.Db, task, "builder", "Inspect the return");
        Check(preview.PacketText.Contains("Inspect the return") && preview.PacketText.Contains(brief.Request)
              && preview.PacketText.Contains(brief.Builder) && !preview.PacketText.Contains(brief.Reviewer)
              && preview.FileNames.Contains("builder-instructions.md"), "the builder sees its project brief, own instructions and direct message in the consent preview");
        int before = b.Local.Requests;
        await b.W.ProposePlanAsync(b.Db, Id(), b.Project, "Plan the release.");
        Check(b.Local.Requests == before + 1 && model == "reviewer-b:2" && packet.Contains(brief.Request)
              && packet.Contains("Sales analyst") && packet.Contains(brief.Reviewer) && !packet.Contains(brief.Builder),
              "the selected lead's assigned model receives the saved brief and only its own named role guidance");
        var dashboard = await b.W.ImportSalesAsync(b.Db, Id(), b.Project, "sample.csv", Encoding.UTF8.GetBytes("Region,Revenue\nUK,-17\n"));
        await b.W.AskSalesFigureAsync(b.Db, Id(), b.Project, dashboard.Id, "UK", "Which cell?", "reviewer");
        Check(model == "reviewer-b:2" && packet.Contains("B2") && packet.Contains("Sales analyst") && packet.Contains(brief.Reviewer)
              && !packet.Contains(brief.Planner) && !packet.Contains(ChartInstructions.Heading), "a figure question includes the named analyst's own instructions and actual cell evidence");
        await b.W.AskSalesFigureAsync(b.Db, Id(), b.Project, dashboard.Id, "UK", "Chart this contribution.", "reviewer");
        Check(packet.Contains(ChartInstructions.Contract) && packet.Contains("B2") && !packet.Contains(brief.Builder),
              "an analyst chart request carries the chart contract, selected cell evidence and the selected role's instructions");

        var hub = CheckpointK.NewHub(b.W, Path.Combine(folder, "layouts"));
        await hub.OpenAsync(b.Db, "Atlas");
        await hub.ShowOverviewCommand.RunAsync();
        Check(hub.OverviewVisible && !hub.InspectorVisible && hub.ProjectRequest == brief.Request && hub.PlanBrief == brief.Request
              && hub.LeadSummary.Contains("Sales analyst") && hub.OverviewLinks.Single() is { Satisfied: false } link && link.Before.Id == task && link.After.Id == follow,
              "the overview reads the saved lead, project brief and directed task dependency from the workspace");
        Check(hub.SelectedAnalyst?.StartsWith("Sales analyst (reviewer)") == true && hub.ReviewerHeading == "Sales analyst (reviewer)",
              "the figure defaults to the named local lead and the channel exposes the same role name");
        await hub.OpenBoardTaskAsync(hub.OverviewLinks[0].Before);
        Check(hub.SelectedTask?.Id == task && hub.BoardVisible && hub.InspectorVisible, "a map node opens its task in the board inspector");
        await hub.ShowOverviewCommand.RunAsync();
        await hub.OpenMenuCommand.RunAsync();
        hub.MenuQuery = "Publish the dashboard";
        await hub.RunMenuEntryCommand.RunAsync(hub.MenuEntries.Single());
        Check(hub.SelectedTask?.Id == follow && hub.BoardVisible && !hub.MenuOpen, "finding a task from the overview opens its board card");
        byte[] financial = Encoding.UTF8.GetBytes("Country,Sales,Sales\nFrance,12,2\nFrance,-4,-1\n");
        var headers = SalesData.Headers("ledger.csv", financial);
        Check(headers.Columns.Select(c => c.Cell).SequenceEqual(["A1", "B1", "C1"]), "the column picker distinguishes duplicate headings by their original cells");
        var badMap = await CheckpointJ.Refused(() => b.W.ImportSalesAsync(b.Db, Id(), b.Project, "ledger.csv", financial, columns: new("A1", "A1")));
        Check(badMap.Code == "sales_invalid_mapping", "the worker refuses a mapping that uses the same cell twice");
        string ledger = Path.Combine(folder, "ledger.csv");
        await File.WriteAllBytesAsync(ledger, financial);
        hub.PickSalesFile = () => Task.FromResult<string?>(ledger);
        hub.ChooseSalesColumns = (_, _) => Task.FromResult<SalesMapping?>(null);
        int count = hub.Tasks.Count;
        await hub.ImportSalesCommand.RunAsync();
        Check(hub.Tasks.Count == count && new ProjectReader(b.Db).Tasks(b.Project).Count == count, "cancelling column selection leaves the project untouched");
        hub.ChooseSalesColumns = (_, _) => Task.FromResult<SalesMapping?>(new("A1", "C1"));
        await hub.ImportSalesCommand.RunAsync();
        await CheckpointJ.Until(() => hub.SalesRows.Count == 1 && hub.SalesRows[0].Total.Total == 1);
        Check(hub.DashboardFocused && !hub.BoardVisible && hub.InspectorColumn == 1, "an imported dashboard opens at reading width with the board accessible in one action");
        await hub.DashboardSizeCommand.RunAsync();
        Check(!hub.DashboardFocused && hub.BoardVisible, "returning from dashboard review restores the task board and selection");
        hub.SelectedSalesRow = hub.SalesRows[0];
        Check(hub.SalesTrace.Contains("C1 “Sales”") && hub.SalesTrace.Contains("C3") && hub.SelectedTask?.Title.Contains("ledger.csv") == true,
              "a native import with named columns opens the right dashboard and traces the selected duplicate Sales header");
        var revised = await b.W.ImportSalesAsync(b.Db, Id(), b.Project, "ledger.csv", financial, columns: new("A1", "B1"));
        var reopened = SalesData.Open(b.Db, revised.Id);
        Check(reopened.Revision == 2 && reopened.Report is { GrandTotal: 8, RegionHeader: "Country", RevenueHeaderCell: "B1" },
              "a changed mapping on identical bytes is saved with its revision and recomputed from the immutable source");
        await b.W.SaveProjectBriefAsync(b.Db, Id(), b.Project, brief with { Revision = 1, Builder = new string('x', ProjectBrief.RoleLimit) });
        var blocked = await b.W.PreviewDispatchAsync(b.Db, task, "builder");
        Check(blocked.Blocker?.Contains("did not fit") == true, "a model cannot run silently without role instructions that exceed its handoff budget");
    }
}
