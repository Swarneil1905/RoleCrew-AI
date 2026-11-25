using System.Globalization;
using System.Runtime.CompilerServices;
using LocalMind.AgentHub.Core;

namespace LocalMind.AgentHub;

/// <summary>One region's total in a sales revision, as the list shows it.</summary>
public sealed record SalesFigureRow(SalesTotal Total, int Revision, double BarLeft, double BarWidth, double Zero)
{
    public string Region => Total.Region;
    public string ExactValue => Total.Total.ToString("0.############################", CultureInfo.InvariantCulture);
    public string Value
    {
        get
        {
            decimal rounded = decimal.Round(Total.Total, 2, MidpointRounding.AwayFromZero);
            return (rounded == Total.Total ? "" : "≈ ") + rounded.ToString("#,##0.##", CultureInfo.InvariantCulture);
        }
    }
    public string LargestCell { get; } = FormatCell(Total.LargestRow);
    private static string FormatCell(SalesRow row) => $"{row.RevenueCell} = {row.Revenue.ToString(CultureInfo.InvariantCulture)}";
    public string RowCount => Total.Rows.Count == 1 ? "1 row" : $"{Total.Rows.Count} rows";
    public string AutomationName => $"{Region}: total {ExactValue}, from {RowCount}, revision {Revision}";
    public override string ToString() => AutomationName;
}

/// <summary>One row of the source table: where the amount sits in the file, the group it was totalled under, and the amount exactly as the file holds it.</summary>
public sealed record SourceRowItem(SalesRow Row, string Address)
{
    public string Group => Row.Region;
    public string Amount => Row.RevenueText;
    public string CopyText => Address + "	" + Amount;
    public string AutomationName => $"{Address}, {Group}, {Amount}";
    public override string ToString() => AutomationName;
}

/// <summary>A stored reply about a figure. The figure came from the file; the reply is model text, shown unchanged, with the cells it names looked up beneath it.</summary>
public sealed record SalesAnswerRow(SalesAnswer A, string VerifiedFigure, SalesReplyCheck? Check = null)
{
    public string Heading => $"You asked about {A.Region}: {A.Question}";
    public string Basis => $"Reply from {A.AskedOf}. Model explanation.";
    public string Answer => A.Answer;
    public ChartMessagePreview ChartPreview { get; } = new(A.Answer);
    public bool HasInteractiveChart => ChartPreview.Chart != null;
    public string ChartExcerpt => ChartPreview.Excerpt;
    public string ChartProblem => ChartPreview.Visual.Refusal ?? "";
    public bool HasChartProblem => ChartProblem.Length > 0;
    public IReadOnlyList<SalesCellCheck> Checks => (Check ?? SalesReplyCheck.None).Cells;
    public string CheckSummary => (Check ?? SalesReplyCheck.None).Summary;
    private int CaveatAt => CheckSummary.IndexOf(" Only the cell values listed here", StringComparison.Ordinal);
    /// <summary>What the check found, then the limits of what it covered, so the limits can sit after the cells.</summary>
    public string CheckHeadline => CaveatAt < 0 ? CheckSummary : CheckSummary[..CaveatAt];
    public string CheckCaveat => CaveatAt < 0 ? "" : CheckSummary[(CaveatAt + 1)..];
    public bool HasCheckCaveat => CaveatAt >= 0;
    public string AutomationName => $"{Heading}. {Basis} {Answer} {CheckSummary}";
    public override string ToString() => AutomationName;
}

/// <summary>Sales import: a CSV or one-sheet workbook becomes a reviewable revision whose figures trace back to cells, and an assigned role can be asked about one figure.</summary>
public sealed partial class HubViewModel
{
    private Func<Task<string?>>? pickSalesFile;
    /// <summary>Supplied by the window: a file picker for .csv and .xlsx.</summary>
    public Func<Task<string?>>? PickSalesFile { get => pickSalesFile; set { pickSalesFile = value; RaiseCommands(); } }
    public Func<string, SalesHeaders, Task<SalesMapping?>>? ChooseSalesColumns { get; set; }
    public WorkspaceCommand ImportSalesCommand { get; private set; } = null!;
    private (string Workspace, string Project, string Task)? expandedDashboard;
    public bool DashboardFocused => center == "board" && expandedDashboard is { } key && path == key.Workspace && selected?.Id == key.Project && selectedTask?.Id == key.Task;
    public string InspectorHeading => "Task details";
    public string DashboardSizeAction => DashboardFocused ? "Back to task board" : "Open dashboard";
    public WorkspaceCommand DashboardSizeCommand { get; private set; } = null!;
    public WorkspaceCommand AskSalesCommand { get; private set; } = null!;
    public WorkspaceCommand OpenSourceRowsChartCommand { get; private set; } = null!;

    private SalesView? Sales => evidence?.Sales;
    private SalesView? salesFor;
    private IReadOnlyList<SalesFigureRow> salesRows = [];
    private (string OutputId, string Region)? salesPick;
    private (string OutputId, string Region, string Text)? salesStatus;
    private long draftVersion;
    private bool salesAsking;
    private string salesQuestion = "";

    public bool SalesVisible => Sales != null;
    public bool SalesTraced => Sales?.Report != null;
    public string SalesProblem => Sales?.Problem ?? "";
    public bool HasSalesProblem => SalesProblem.Length > 0;
    public string SalesHeading => Sales is { Report: { } r } s ? $"{r.RevenueHeader} by {r.RegionHeader} · {r.FileName} · revision {s.Revision}" : "";
    public IReadOnlyList<SalesFigureRow> SalesRows => salesRows;
    public const int SalesPlotPageSize = 12;
    private int salesPlotPage;
    public int SalesPlotPage => salesPlotPage;
    public int SalesPlotStart => salesPlotPage * SalesPlotPageSize;
    public IReadOnlyList<SalesFigureRow> SalesPlotRows => salesRows.Skip(SalesPlotStart).Take(SalesPlotPageSize).ToArray();
    public string SalesPlotPageLabel => salesRows.Count == 0 ? "No figures" : $"Groups {SalesPlotStart + 1}–{Math.Min(SalesPlotStart + SalesPlotPageSize, salesRows.Count)} of {salesRows.Count} · same scale on every page";
    public bool SalesPlotHasPrevious => salesPlotPage > 0;
    public bool SalesPlotHasNext => SalesPlotStart + SalesPlotPageSize < salesRows.Count;
    public void SetSalesPlotPage(int page)
    {
        int next = Math.Clamp(page, 0, Math.Max(0, (salesRows.Count - 1) / SalesPlotPageSize));
        if (next == salesPlotPage) return;
        salesPlotPage = next;
        foreach (var n in new[] { nameof(SalesPlotRows), nameof(SalesPlotPage), nameof(SalesPlotPageLabel), nameof(SalesPlotHasPrevious), nameof(SalesPlotHasNext) }) Notify(n);
    }
    public IReadOnlyList<string> SalesChartModes { get; } = ["Bars", "Points", "Connected comparison"];
    private string salesChartMode = "Connected comparison";
    public string SalesChartMode
    {
        get => salesChartMode;
        set
        {
            if (!SalesChartModes.Contains(value) || salesChartMode == value) return;
            salesChartMode = value;
            foreach (var n in new[] { nameof(SalesChartMode), nameof(SalesBarsVisible), nameof(SalesPlotVisible), nameof(SalesChartCaption) }) Notify(n);
        }
    }
    public bool SalesBarsVisible => SalesTraced && SalesChartMode == "Bars";
    public bool SalesPlotVisible => SalesTraced && SalesChartMode != "Bars";
    public string SalesChartCaption => SalesChartMode == "Connected comparison"
        ? "Categories in alphabetical order, joined for comparison. This is not a time trend. Select a point to see its source rows."
        : "Select a figure to see its exact total and source rows. ≈ marks a rounded display value.";
    public string ChartAutomationName => $"{ChartHeading}. Select a figure to see its source rows.";

    /// <summary>The figure the owner picked. It belongs to one output: another revision, task or workspace clears it.</summary>
    public SalesFigureRow? SelectedSalesRow
    {
        get => salesPick is { } p && Sales?.OutputId == p.OutputId ? salesRows.FirstOrDefault(r => r.Region == p.Region) : null;
        set
        {
            if (value == null || Sales == null) return; // the list clears its selection when it is refilled; that is not the owner's choice
            if (!salesRows.Contains(value) || salesPick == (Sales.OutputId, value.Region)) return;
            SalesQuestion = "";
            salesPick = (Sales.OutputId, value.Region);
            SetSalesPlotPage(salesRows.ToList().IndexOf(value) / SalesPlotPageSize);
            NotifySalesPick();
        }
    }
    public bool HasSalesPick => SelectedSalesRow != null;
    public bool HasSourceRowsChart => SalesTraced && SourceRows.Count > 0;

    public IReadOnlyList<SalesRow> SourceRows => SelectedSalesRow?.Total.Rows ?? [];
    public bool HasManySourceRows => SourceRows.Count > 8;
    public string SourceRowsLabel => $"View all {SourceRows.Count:N0} source rows";

    public string SalesTrace
    {
        get
        {
            if (SelectedSalesRow is not { } row || Sales?.Report is not { } report) return "";
            var total = row.Total;
            var lines = new List<string>
            {
                $"{total.Region}: {row.ExactValue} · revision {Sales.Revision}",
                $"{report.FileName} · {report.Sheet}",
                $"Group by {report.RegionHeaderCell} “{report.RegionHeader}”. Sum {report.RevenueHeaderCell} “{report.RevenueHeader}”.",
            };
            if (HasManySourceRows)
                lines.Add($"Sum of {row.RowCount}. Largest cell value: {row.LargestCell}.");
            else
            {
                lines.Add("Calculation: " + total.Calculation);
                lines.AddRange(total.Rows.Select(source => source.TraceLine));
            }
            return string.Join("\n", lines);
        }
    }

    // --- The explorer: imported workbooks listed under the project ----------------------------------------------
    private IReadOnlyList<DeliverableItem> deliverables = [];
    public IReadOnlyList<DeliverableItem> Deliverables => deliverables;
    public bool HasDeliverables => deliverables.Count > 0;
    public DeliverableItem? LatestDeliverable => deliverables.FirstOrDefault();
    public bool ProjectIsEmpty => Tasks.Count == 0 && !HasProjectRequest;
    private void SetDeliverables(IReadOnlyList<DeliverableItem> items)
    {
        if (deliverables.SequenceEqual(items)) return;
        deliverables = items;
        foreach (var n in new[] { nameof(Deliverables), nameof(HasDeliverables), nameof(LatestDeliverable), nameof(SelectedDeliverable) }) Notify(n);
    }
    /// <summary>The workbook on screen. Choosing one opens its saved revision in the dashboard.</summary>
    public DeliverableItem? SelectedDeliverable
    {
        get => DashboardFocused ? deliverables.FirstOrDefault(d => d.TaskId == selectedTask?.Id) : null;
        set { if (value != null && !ReferenceEquals(value, SelectedDeliverable)) _ = OpenDeliverableAsync(value.TaskId); }
    }
    public WorkspaceCommand OpenDeliverableCommand { get; private set; } = null!;
    public Task OpenDeliverableAsync(string taskId)
    {
        if (selected == null || Tasks.FirstOrDefault(t => t.Id == taskId) is not { } task) return Task.CompletedTask;
        SetCenter("board");
        SelectedTask = task;
        expandedDashboard = (path!, selected.Id, task.Id); showInspector = true;
        Layout(); RaiseCommands();
        Notify(nameof(SelectedDeliverable));
        return Task.CompletedTask;
    }

    // --- The dashboard view: one header, the chart above a source table, and the analyst beside them ---------------
    public string DashboardCrumb => Sales?.Report is { } r ? $"{selected?.Name}  /  Deliverables  /  {r.FileName}" : "";
    public string DashboardTitle => Sales?.Report is { } r ? $"{r.RevenueHeader} by {r.RegionHeader}" : "";
    public string DashboardRevision => Sales is { } s ? $"Revision {s.Revision}" : "";
    public string DashboardState => HasDecisionBadge ? (DecisionBadge.StartsWith("Accepted") ? "Accepted by you" : "Changes requested") : CanDecide ? "Waiting for your decision" : IsStale ? "Newer revision waiting" : "Not accepted";
    public bool DashboardPending => !HasDecisionBadge;
    public string ChartHeading => Sales?.Report is { } r ? $"{r.RevenueHeader} by {r.RegionHeader}" : "";
    public string SourceHeading => SelectedSalesRow is { } row ? $"Source rows · {row.Region} · {row.RowCount}" : "Source rows";
    public string SourceDetail => Sales?.Report is { } r ? $"{r.Sheet} · group by {r.RegionHeaderCell} “{r.RegionHeader}”, sum {r.RevenueHeaderCell} “{r.RevenueHeader}”" : "";
    public string SourceRegionHeader => Sales?.Report?.RegionHeader ?? "";
    public string SourceRevenueHeader => Sales?.Report?.RevenueHeader ?? "";
    public string SelectedFigureValue => SelectedSalesRow?.Value ?? "";
    public string SelectedFigureNote => SelectedSalesRow is { } r ? $"{r.RowCount} contributing · exact total {r.ExactValue}" : "";

    private (string OutputId, string Region)? tableKey;
    private IReadOnlyList<SourceRowItem> sourceTable = [];
    private SourceRowItem? sourcePick;
    public IReadOnlyList<SourceRowItem> SourceTable => sourceTable;
    /// <summary>The row the owner is looking at. A citation, a click or the arrow keys move it; copying returns its address and original amount.</summary>
    public SourceRowItem? SelectedSourceRow
    {
        get => sourcePick;
        set { if (value == null || value == sourcePick || !sourceTable.Contains(value)) return; sourcePick = value; Notify(); RaiseCommands(); }
    }
    public WorkspaceCommand CopySourceRowCommand { get; private set; } = null!;

    private void SyncSourceTable()
    {
        var key = SelectedSalesRow is { } row && Sales is { } view ? (view.OutputId, row.Region) : ((string, string)?)null;
        if (key == tableKey) return;
        tableKey = key; sourcePick = null;
        sourceTable = key == null ? [] : [.. SelectedSalesRow!.Total.Rows.Select(r => new SourceRowItem(r, SalesData.Where(Sales!.Report!, r.RevenueCell)))];
        foreach (var n in new[] { nameof(SourceTable), nameof(SelectedSourceRow), nameof(SourceHeading) }) Notify(n);
    }

    /// <summary>Selects the table row a checked citation names. False when the cell is not one of this figure's rows.</summary>
    public bool RevealSourceRow(string? cell)
    {
        var hit = cell == null ? null : sourceTable.FirstOrDefault(r => r.Row.RevenueCell == cell || r.Row.RegionCell == cell);
        if (hit == null)
        {
            if (cell != null && Sales != null && SelectedSalesRow is { } row) SetSalesStatus(Sales.OutputId, row.Region, $"{cell} is not one of the {row.Region} rows. Select the group it belongs to, then show the row.");
            return false;
        }
        SelectedSourceRow = hit;
        return true;
    }

    private bool analystOpen = true, analystDetail;
    private double analystWidth = 400;
    /// <summary>Wide: the panel beside the document, as the owner left it. Narrow: a detail view that replaces the document until the owner goes back.</summary>
    public bool AnalystOpen => narrow ? analystDetail : analystOpen;
    public bool AnalystClosed => !AnalystOpen;
    public bool AnalystBeside => analystOpen && !narrow;
    public bool DocumentVisible => !(narrow && analystDetail);
    public Avalonia.Layout.HorizontalAlignment HeaderActionsAlign => narrow ? Avalonia.Layout.HorizontalAlignment.Left : Avalonia.Layout.HorizontalAlignment.Right;
    /// <summary>Wide, the composer stays pinned and only the conversation scrolls. Narrow, the whole panel scrolls so nothing is out of reach.</summary>
    public Avalonia.Controls.Primitives.ScrollBarVisibility AnalystScroll => narrow ? Avalonia.Controls.Primitives.ScrollBarVisibility.Auto : Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
    public int HeaderActionsRow => narrow ? 2 : 0;
    public int HeaderActionsRowSpan => narrow ? 1 : 2;
    public int HeaderActionsColumn => narrow ? 0 : 1;
    public int HeaderActionsColumnSpan => narrow ? 2 : 1;
    public int AnalystGridColumn => narrow ? 0 : 2;
    public int AnalystGridSpan => narrow ? 3 : 1;
    /// <summary>The analyst pane's grid column. Dragging the splitter writes back here; a closed pane takes no width.</summary>
    public Avalonia.Controls.GridLength AnalystColumn
    {
        get => new(AnalystBeside ? analystWidth : 0);
        set { if (AnalystBeside && value.IsAbsolute && value.Value >= 300) analystWidth = Math.Min(value.Value, 760); }
    }
    public double AnalystWidth => analystWidth;
    public WorkspaceCommand ToggleAnalystCommand { get; private set; } = null!;
    private void NotifyAnalyst()
    {
        foreach (var n in new[] { nameof(AnalystOpen), nameof(AnalystClosed), nameof(AnalystBeside), nameof(DocumentVisible), nameof(AnalystGridColumn), nameof(AnalystGridSpan), nameof(AnalystColumn), nameof(AnalystScroll), nameof(HeaderActionsAlign), nameof(HeaderActionsRow), nameof(HeaderActionsRowSpan), nameof(HeaderActionsColumn), nameof(HeaderActionsColumnSpan) }) Notify(n);
    }

    /// <summary>Each role with the model it actually uses here. Asking one does not change its assignment.</summary>
    /// <summary>Choices, label→role map and selection, published together and never mutated afterwards.</summary>
    private sealed record AnalystSet(IReadOnlyList<string> Choices, IReadOnlyDictionary<string, string> Roles, string? Selected);
    private AnalystSet analysts = new([], new Dictionary<string, string>(), null);
    private readonly object analystGate = new();
    private string? preferredAnalystRole;
    private (string Workspace, string Project)? analystScope;
    public IReadOnlyList<string> AnalystChoices => analysts.Choices;
    public bool NeedsLocalAnalyst => AnalystChoices.Count == 0;
    public string? SelectedAnalyst
    {
        get => analysts.Selected;
        set
        {
            lock (analystGate)
            {
                var set = analysts;
                if (value == null || !set.Roles.TryGetValue(value, out var role) || value == set.Selected) return;
                preferredAnalystRole = role;
                analysts = set with { Selected = value };
            }
            Notify(); RaiseCommands();
        }
    }

    private void SyncAnalysts()
    {
        AnalystSet before, after;
        // LoadTeamAsync and SyncSales can overlap on headless continuations; the gate keeps preference and publication in step.
        lock (analystGate)
        {
            if (CurrentTeam is not { } current || path is not { } ws) return;
            var scope = (ws, current.Settings.ProjectId);
            if (analystScope != scope) preferredAnalystRole = null;
            analystScope = scope;
            var roles = new Dictionary<string, string>();
            var choices = new List<string>();
            foreach (var role in Team.Roles)
            {
                var assignment = current.Assignments.FirstOrDefault(a => a.Role == role);
                var connection = current.Connections.FirstOrDefault(c => c.Id == assignment?.ConnectionId);
                if (assignment == null || connection is not { IsCloud: false }) continue;
                string label = $"{current.Brief?.DisplayRole(role) ?? role} · {assignment.ModelId} · {connection.Label}";
                roles.Add(label, role);
                choices.Add(label);
            }
            string preferred = preferredAnalystRole ?? current.Brief?.LeadRole ?? "planner";
            string? selected = choices.FirstOrDefault(c => roles[c] == preferred) ?? choices.FirstOrDefault();
            before = analysts;
            // Reuse the published list when unchanged so the ComboBox does not reset.
            after = new(before.Choices.SequenceEqual(choices) ? before.Choices : choices, roles, selected);
            analysts = after;
        }
        if (!ReferenceEquals(before.Choices, after.Choices)) { Notify(nameof(AnalystChoices)); Notify(nameof(NeedsLocalAnalyst)); }
        Notify(nameof(SelectedAnalyst)); RaiseCommands();
    }
    public string SalesQuestion
    {
        get => salesQuestion;
        set
        {
            if (salesQuestion == value) return;
            salesQuestion = value ?? "";
            draftVersion++;
            Notify(nameof(SalesQuestion)); RaiseCommands();
        }
    }
    public string SalesAskStatus => salesStatus is { } s && salesPick == (s.OutputId, s.Region) ? s.Text : "";
    public IReadOnlyList<SalesAnswerRow> SalesAnswers => SelectedSalesRow is { } row && Sales is { Report: { } report } view
        ? [.. view.Answers.Where(a => a.Region == row.Region).Reverse().Select(a => new SalesAnswerRow(a, $"Verified total: {row.ExactValue} from {row.RowCount} in revision {view.Revision}. Largest cell value: {row.LargestCell}.", CheckAnswer(report, a)))] : [];
    public bool HasSalesAnswers => SalesAnswers.Count != 0;

    // Per report instance: the cell index is built once and each reply is checked once, however often the list is redrawn.
    // Keyed by the immutable report, so an overlapping refresh can never pair a reply with another revision's index.
    private sealed class SalesReportChecks(SalesReport report)
    {
        private Dictionary<string, SalesRow>? index;
        private readonly Dictionary<string, SalesReplyCheck> checks = [];
        public SalesReplyCheck Check(SalesAnswer a)
        {
            lock (checks)
            {
                if (!checks.TryGetValue(a.Id, out var check))
                    checks[a.Id] = check = SalesData.CheckReply(report, a.Region, a.Answer, index ??= SalesData.CellIndex(report));
                return check;
            }
        }
    }
    private readonly ConditionalWeakTable<SalesReport, SalesReportChecks> salesChecks = new();
    private SalesReplyCheck CheckAnswer(SalesReport report, SalesAnswer a) => salesChecks.GetValue(report, r => new(r)).Check(a);

    private void SetSalesStatus(string outputId, string region, string text)
    {
        salesStatus = (outputId, region, text);
        Notify(nameof(SalesAskStatus));
    }

    private void SyncSales()
    {
        if (!ReferenceEquals(salesFor, Sales))
        {
            if (salesFor?.OutputId != Sales?.OutputId)
            {
                salesPick = null;
                salesPlotPage = 0;
                SalesQuestion = "";
                draftVersion++;
            }
            salesFor = Sales;
            if (Sales is { Report: { } report } view)
            {
                double min = Math.Min(0, (double)report.Totals.Min(g => g.Total));
                double max = Math.Max(0, (double)report.Totals.Max(g => g.Total));
                double scale = max > min ? TrackWidth / (max - min) : 0;
                double zero = -min * scale;
                salesRows = [.. report.Totals.Select(g =>
                {
                    double width = (double)g.Total * scale;
                    return new SalesFigureRow(g, view.Revision, zero + Math.Min(width, 0), Math.Abs(width), zero);
                })];
            }
            else salesRows = [];
            SetSalesPlotPage(salesPlotPage);
            foreach (var n in new[] { nameof(SalesVisible), nameof(SalesTraced), nameof(SalesProblem), nameof(HasSalesProblem), nameof(SalesHeading), nameof(SalesRows), nameof(SalesBarsVisible), nameof(SalesPlotVisible), nameof(ChartAutomationName) }) Notify(n);
        }
        SyncAnalysts();
        NotifySalesPick();
    }

    private void NotifySalesPick()
    {
        Notify(nameof(SelectedSalesRow)); Notify(nameof(HasSalesPick)); Notify(nameof(HasSourceRowsChart)); Notify(nameof(SalesTrace)); Notify(nameof(SourceRows)); Notify(nameof(SourceRowsLabel)); Notify(nameof(HasManySourceRows)); Notify(nameof(SalesAnswers)); Notify(nameof(HasSalesAnswers)); Notify(nameof(SalesAskStatus));
        SyncSourceTable();
        foreach (var n in new[] { nameof(SelectedFigureValue), nameof(SelectedFigureNote), nameof(SourceHeading), nameof(DashboardCrumb), nameof(DashboardTitle), nameof(DashboardRevision), nameof(DashboardState), nameof(DashboardPending), nameof(ChartHeading), nameof(SourceRegionHeader), nameof(SourceRevenueHeader), nameof(SourceDetail) }) Notify(n);
        RaiseCommands();
    }

    private WorkspaceCommand[] InitSales()
    {
        OpenSourceRowsChartCommand = new(_ => HasSourceRowsChart && OpenChartWindow != null, _ =>
        {
            if (Sales is { Report: not null } view && SelectedSalesRow is { } row)
                OpenChartWindow?.Invoke(ChartArtifact.FromRows(view, row.Region));
            return Task.CompletedTask;
        });
        DashboardSizeCommand = new(_ => SalesVisible && selectedTask != null, _ =>
        {
            if (DashboardFocused) { expandedDashboard = null; if (narrow) showInspector = false; }
            else { SetCenter("board"); expandedDashboard = (path!, selected!.Id, selectedTask!.Id); showInspector = true; }
            Layout();
            return Task.CompletedTask;
        });
        OpenDeliverableCommand = new(_ => LatestDeliverable != null, _ => OpenDeliverableAsync(LatestDeliverable!.TaskId));
        ToggleAnalystCommand = new(_ => DashboardFocused, _ => { if (narrow) analystDetail = !analystDetail; else { analystOpen = !analystOpen; SaveLayout(); } NotifyAnalyst(); return Task.CompletedTask; });
        CopySourceRowCommand = new(_ => sourcePick != null && Clipboard != null, _ => Clipboard!(sourcePick!.CopyText));
        ImportSalesCommand = new(_ => CanWrite && selected != null && PickSalesFile != null, async _ =>
        {
            if (path is not string ws || selected is not { } project) return;
            if (await PickSalesFile!() is not string file || path != ws || selected?.Id != project.Id) return;
            string name = Path.GetFileName(file);
            byte[] bytes;
            try
            {
                long size = new FileInfo(file).Length;
                if (size > SalesData.MaxFileBytes) { ShowNotice($"“{name}” is {size / 1048576.0:0.#} MB. RoleCrew imports files up to {SalesData.MaxFileBytes / 1048576} MB. Split the file or remove columns you do not need, then import it again.", "Choose another file", ImportSalesCommand); return; }
                bytes = await File.ReadAllBytesAsync(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ShowNotice($"“{name}” could not be read. Close it in other programs, then import it again.", "Choose another file", ImportSalesCommand); return; }
            string digest = ProjectStore.Hash(bytes);
            bool Here() => path == ws && selected?.Id == project.Id;
            async Task Send(SalesMapping? columns)
            {
                if (!Here()) return;
                bool needsColumns = false;
                string? error = await Submit($"sales|{ws}|{project.Id}|{digest}|{name}|{columns?.RegionCell}|{columns?.RevenueCell}", ws, async id =>
                {
                    CommandResult result;
                    try { result = await (await Worker()).ImportSalesAsync(ws, id, project.Id, name, bytes, columns: columns); }
                    catch (WorkerException ex) when (ex.Error.Code is "sales_missing_column" or "sales_ambiguous_column")
                    {
                        needsColumns = true;
                        throw;
                    }
                    if (Here()) { nextSelectId = result.Detail; showInspector = true; Layout(); }
                    return result;
                });
                if (!Here()) return;
                if (error == null)
                {
                    SetCenter("board");
                    if (selectedTask != null) { expandedDashboard = (ws, project.Id, selectedTask.Id); showInspector = true; Layout(); }
                    return;
                }
                if (needsColumns && columns == null && ChooseSalesColumns != null)
                {
                    var headers = await Task.Run(() => SalesData.Headers(name, bytes));
                    if (headers.Columns.Count < 2) { ShowNotice("The header row needs two named columns to group and total sales.", "Choose another file", ImportSalesCommand); return; }
                    if (Here() && await ChooseSalesColumns(name, headers) is { } choice) await Send(choice);
                    return;
                }
                if (pending is { Uncertain: true }) ShowNotice(error, "Try again", new(_ => Here(), _ => Send(columns)));
                else ShowNotice(error, "Choose another file", ImportSalesCommand);
            }
            await Send(null);
        });

        AskSalesCommand = new(_ => CanWrite && !salesAsking && SelectedSalesRow != null && SelectedAnalyst != null && SalesQuestion.Trim().Length > 0, async _ =>
        {
            // Everything the question is about is fixed now; a later selection change cannot redirect it.
            // Label and role come from one published set, so the role asked is the one on screen.
            if (analysts is not { Selected: { } who } set) return;
            string role = set.Roles[who];
            string name = CurrentTeam?.Brief?.DisplayRole(role) ?? role;
            var view = Sales!; var row = SelectedSalesRow!;
            string ws = path!, project = selected!.Id, question = SalesQuestion.Trim(), click = Guid.NewGuid().ToString("N");
            long version = draftVersion;
            async Task Send()
            {
                salesAsking = true; RaiseCommands();
                SetSalesStatus(view.OutputId, row.Region, $"Asking the {name} about {row.Region} in revision {view.Revision}. A model on this computer can take a minute.");
                string? error;
                try { error = await Submit($"salesask|{ws}|{view.OutputId}|{row.Region}|{role}|{click}", ws, async id => await (await Worker()).AskSalesFigureAsync(ws, id, project, view.OutputId, row.Region, question, role)); }
                finally { salesAsking = false; RaiseCommands(); }
                if (error == null)
                {
                    SetSalesStatus(view.OutputId, row.Region, $"The {name}'s reply about {row.Region} is saved below.");
                    if (draftVersion == version && path == ws && selected?.Id == project && salesPick == (view.OutputId, row.Region)) SalesQuestion = "";
                    return;
                }
                SetSalesStatus(view.OutputId, row.Region, $"Not answered. {error}");
                if (pending is { Uncertain: true }) ShowNotice(error, "Try again", new(_ => true, _ => Send()));
            }
            await Send();
        });
        return [ImportSalesCommand, AskSalesCommand, DashboardSizeCommand, ToggleAnalystCommand, CopySourceRowCommand, OpenDeliverableCommand, OpenSourceRowsChartCommand];
    }
}
