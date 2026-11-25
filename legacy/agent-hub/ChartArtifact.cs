using System.Globalization;
using LocalMind.AgentHub.Core;

namespace LocalMind.AgentHub;

public sealed record ArtifactCell(string Cell, string Amount);
public sealed record ArtifactPoint(string Label, double Value, string Exact, IReadOnlyList<ArtifactCell>? Rows);
public sealed record ChartArtifact(string Source, string Title, string Context, string Group, string Measure, string Unit,
    string Order, string Kind, int Selected, IReadOnlyList<ArtifactPoint> Points, string Sheet = "", bool IsRowChart = false)
{
    public static ChartArtifact FromSheet(SalesView view, string? selected)
    {
        var report = view.Report ?? throw new ArgumentException("Missing source report.", nameof(view));
        var points = report.Totals.Select(total => new ArtifactPoint(total.Region, (double)total.Total,
            total.Total.ToString("0.############################", CultureInfo.InvariantCulture), total.Rows.Select(row => new ArtifactCell(
                report.Format == "CSV" ? row.RevenueCell : $"{report.Sheet}!{row.RevenueCell}", row.RevenueText)).ToArray())).ToArray();
        return new("sheet", $"{report.RevenueHeader} by {report.RegionHeader}", $"{report.FileName} · revision {view.Revision}",
            report.RegionHeader, report.RevenueHeader, "", $"Grouped by {report.RegionHeader}, in alphabetical order. Each point sums its source rows.",
            "bar", Math.Max(0, Array.FindIndex(points, point => point.Label == selected)), points,
            report.Format == "CSV" ? report.FileName : report.Sheet);
    }

    public static ChartArtifact FromModel(Chart chart, string context) => new("model", chart.Title, context,
        "point", chart.Title, chart.Unit, "Points follow the order supplied by the agent.", chart.Kind, 0,
        chart.Points.Select(p => new ArtifactPoint(p.Label, p.Value, p.Value.ToString("R", CultureInfo.InvariantCulture), null)).ToArray());

    /// <summary>One point per actual amount cell of one selected group. This projection never reads model replies.</summary>
    public static ChartArtifact FromRows(SalesView view, string region)
    {
        var report = view.Report ?? throw new ArgumentException("Missing source report.", nameof(view));
        var total = report.Totals.SingleOrDefault(t => t.Region == region)
            ?? throw new ArgumentException("The selected group is not in this revision.", nameof(region));
        if (total.Rows.Count == 0) throw new ArgumentException("The selected group has no source rows.", nameof(region));
        var points = total.Rows.OrderBy(row => row.Row).Select(row =>
        {
            string cell = report.Format == "CSV" ? row.RevenueCell : $"{report.Sheet}!{row.RevenueCell}";
            return new ArtifactPoint(cell, (double)row.Revenue, row.Revenue.ToString("0.############################", CultureInfo.InvariantCulture),
                [new ArtifactCell(cell, row.RevenueText)]);
        }).ToArray();
        return new("sheet", $"{report.RevenueHeader} contributions · {region}", $"{report.FileName} · revision {view.Revision} · {report.RegionHeader}: {region}",
            "source cell", $"{report.RevenueHeader} per source row", "",
            $"Source row order for {report.RegionHeader} “{region}”. Each point is one amount cell; group-label cells are not amounts.",
            "bar", 0, points, report.Format == "CSV" ? report.FileName : report.Sheet, IsRowChart: true);
    }
}

public sealed partial class HubViewModel
{
    public Action<ChartArtifact>? OpenChartWindow { get; set; }
    public WorkspaceCommand OpenInteractiveChartCommand { get; private set; } = null!;
    public static bool HasMessageChart(string text) => Visuals.Parse(text).Chart != null;

    public bool TryOpenMessageChart(string text, string context)
    {
        if (OpenChartWindow == null || Visuals.Parse(text).Chart is not { } chart) return false;
        OpenChartWindow(ChartArtifact.FromModel(chart, context));
        return true;
    }

    private Task OpenInteractiveChart()
    {
        if (Sales is { Report: not null } sale && sale.OutputId == Review?.OutputId)
            OpenChartWindow?.Invoke(ChartArtifact.FromSheet(sale, SelectedSalesRow?.Region));
        else if (Visual.Chart is { } chart && Review is { } revision)
            OpenChartWindow?.Invoke(ChartArtifact.FromModel(chart, $"{selectedTask?.Title} · revision {revision.Revision}"));
        return Task.CompletedTask;
    }
}
