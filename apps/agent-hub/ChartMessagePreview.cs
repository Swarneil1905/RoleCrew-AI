using System.Text;
using LocalMind.AgentHub.Core;

namespace LocalMind.AgentHub;

public sealed record ChartPreviewMark(double X, double Y);

/// <summary>Immutable presentation of one reply. Parse once per message, never during rendering.</summary>
public sealed class ChartMessagePreview
{
    public VisualResult Visual { get; }
    public Chart? Chart => Visual.Chart;
    public string Excerpt { get; }
    public IReadOnlyList<ChartPreviewMark> Marks { get; }
    public double Zero { get; }
    public ChartMessagePreview(string original)
    {
        Visual = Visuals.Parse(original);
        if (Chart is not { } chart) { Excerpt = original; Marks = []; return; }
        var prose = new StringBuilder(); string? fence = null;
        foreach (string line in original.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                if (fence == null) { fence = line[3..].Trim().ToLowerInvariant(); if (fence != "chart") prose.AppendLine(line); }
                else { if (fence != "chart") prose.AppendLine(line); fence = null; }
            }
            else if (fence != "chart") prose.AppendLine(line);
        }
        string text = prose.ToString().Replace("\r\n", "\n").Trim();
        Excerpt = text.Length > 400 ? text[..400].TrimEnd() + "…" : text;
        double magnitude = Math.Max(1, chart.Points.Max(p => Math.Abs(p.Value)));
        double min = Math.Min(0, chart.Points.Min(p => p.Value / magnitude));
        double max = Math.Max(0, chart.Points.Max(p => p.Value / magnitude));
        double span = max - min;
        double Y(double value) => span == 0 ? .5 : 1 - (value / magnitude - min) / span;
        Zero = Y(0);
        Marks = chart.Points.Select((p, i) => new ChartPreviewMark((i + .5) / chart.Points.Count, Y(p.Value))).ToArray();
    }
}
