using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;

namespace LocalMind.AgentHub.Core;

public sealed record ChartPoint(string Label, double Value);
public sealed record Chart(string Kind, string Title, string Unit, IReadOnlyList<ChartPoint> Points);
/// <summary>Either a chart, a reason it is not shown, or neither (the revision holds no visual at all).</summary>
public sealed record VisualResult(Chart? Chart, string? Refusal);

/// <summary>
/// AH55 · what a task revision may show as a view: a fenced ```chart block holding JSON data for a bar or line chart. Nothing else is drawn:
/// no HTML, scripts, remote images or other fenced formats are executed or fetched; they are named and refused.
/// </summary>
public static class Visuals
{
    public const int MaxPoints = 50;
    private static readonly string[] Unsupported = ["html", "svg", "javascript", "js", "script", "mermaid", "interactive", "iframe", "vega", "vega-lite", "plotly", "d3"];

    public static VisualResult Parse(string? text)
    {
        if (string.IsNullOrEmpty(text)) return new(null, null);
        string? body = null;
        foreach (var block in Blocks(text))
        {
            if (block.Lang == "chart") { body ??= block.Body; continue; }
            if (Unsupported.Contains(block.Lang)) return new(null, $"This revision contains {block.Lang} content. Agent Hub draws only bar and line charts from a chart block, so it was not rendered.");
        }
        if (body == null) return new(null, null);
        JsonNode? n;
        try { n = JsonNode.Parse(body); } catch (JsonException e) { return new(null, "The chart block is not valid JSON, so it was not drawn (" + e.Message.TrimEnd('.') + ")."); }
        if (n is not JsonObject o) return new(null, "The chart block must be a JSON object with type, title and points, so it was not drawn.");
        string kind = (Str(o["type"]) ?? "").ToLowerInvariant();
        if (kind is not ("bar" or "line")) return new(null, $"Chart type “{Str(o["type"])}” is not supported. Use bar or line.");
        if (o["points"] is not JsonArray arr || arr.Count == 0) return new(null, "The chart has no points, so there is nothing to draw.");
        if (arr.Count > MaxPoints) return new(null, $"The chart has {arr.Count} points; at most {MaxPoints} are drawn.");
        var points = new List<ChartPoint>();
        for (int i = 0; i < arr.Count; i++)
        {
            if (arr[i] is not JsonObject pt) return new(null, $"Point {i + 1} must be an object with a label and a value, so the chart was not drawn.");
            string? label = Str(pt["label"]); double? value = pt["value"] is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
            if (string.IsNullOrWhiteSpace(label) || label.Length > 60 || value is not { } x || double.IsNaN(x) || double.IsInfinity(x)) return new(null, $"Point {i + 1} needs a label of at most 60 characters and a finite number as its value, so the chart was not drawn.");
            points.Add(new(label, x));
        }
        return new(new(kind, Str(o["title"]) ?? "Chart", Str(o["unit"]) ?? "", points), null);
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static IEnumerable<(string Lang, string Body)> Blocks(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n'); string? lang = null; var body = new StringBuilder();
        foreach (var line in lines)
        {
            if (line.StartsWith("```")) { if (lang == null) { lang = line[3..].Trim().ToLowerInvariant(); body.Clear(); } else { yield return (lang, body.ToString()); lang = null; } }
            else if (lang != null) body.AppendLine(line);
        }
    }

    /// <summary>The value axis both the SVG and the native view use: it always includes zero.</summary>
    public static (double Min, double Max, double Span) Range(Chart c)
    {
        double max = Math.Max(c.Points.Max(p => p.Value), 0), min = Math.Min(c.Points.Min(p => p.Value), 0);
        return (min, max, max - min == 0 ? 1 : max - min);
    }

    public static string Fingerprint(string sourceText) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sourceText)))[..12].ToLowerInvariant();

    /// <summary>One self-contained, static SVG: no script, no links, no external files. The task, revision, output id and a fingerprint of the revision text are in the picture's caption and its metadata.</summary>
    public static string ExportSvg(Chart c, string task, string taskTitle, int revision, string outputId, string sourceText)
    {
        string id = $"{taskTitle} · revision {revision} · output {outputId} · text {Fingerprint(sourceText)}";
        var (min, max, span) = Range(c);
        const int W = 640, H = 360, L = 60, T = 40, B = 90; int pw = W - L - 20, ph = H - T - B;
        double Y(double v) => T + ph - (v - min) / span * ph;
        static string F(double d) => d.ToString("0.##", CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {W} {H}\" width=\"{W}\" height=\"{H}\" role=\"img\" aria-label=\"{X(c.Title)}\">");
        sb.Append($"<title>{X(c.Title)}</title><desc>{X(id)}</desc><metadata>task={X(task)};revision={revision};output={X(outputId)};text={Fingerprint(sourceText)}</metadata>");
        sb.Append($"<rect width=\"{W}\" height=\"{H}\" fill=\"#ffffff\"/><text x=\"{L}\" y=\"24\" font-family=\"sans-serif\" font-size=\"16\" font-weight=\"bold\">{X(c.Title)}{(c.Unit.Length > 0 ? " (" + X(c.Unit) + ")" : "")}</text>");
        sb.Append($"<line x1=\"{L}\" y1=\"{F(Y(0))}\" x2=\"{W - 20}\" y2=\"{F(Y(0))}\" stroke=\"#444\"/><line x1=\"{L}\" y1=\"{T}\" x2=\"{L}\" y2=\"{T + ph}\" stroke=\"#444\"/>");
        sb.Append($"<text x=\"{L - 6}\" y=\"{T + 4}\" font-family=\"sans-serif\" font-size=\"11\" text-anchor=\"end\">{F(max)}</text><text x=\"{L - 6}\" y=\"{T + ph}\" font-family=\"sans-serif\" font-size=\"11\" text-anchor=\"end\">{F(min)}</text>");
        double step = (double)pw / c.Points.Count; var line = new StringBuilder();
        for (int i = 0; i < c.Points.Count; i++)
        {
            var p = c.Points[i]; double cx = L + step * (i + .5), top = Y(Math.Max(p.Value, 0)), bottom = Y(Math.Min(p.Value, 0));
            if (c.Kind == "bar") sb.Append($"<rect x=\"{F(cx - step * .35)}\" y=\"{F(top)}\" width=\"{F(step * .7)}\" height=\"{F(Math.Max(bottom - top, 1))}\" fill=\"#2b6cb0\"><title>{X(p.Label)}: {F(p.Value)}</title></rect>");
            else { line.Append($"{F(cx)},{F(Y(p.Value))} "); sb.Append($"<circle cx=\"{F(cx)}\" cy=\"{F(Y(p.Value))}\" r=\"3.5\" fill=\"#2b6cb0\"><title>{X(p.Label)}: {F(p.Value)}</title></circle>"); }
            sb.Append($"<text x=\"{F(cx)}\" y=\"{T + ph + 14}\" font-family=\"sans-serif\" font-size=\"10\" text-anchor=\"end\" transform=\"rotate(-40 {F(cx)} {T + ph + 14})\">{X(p.Label)}</text>");
        }
        if (c.Kind == "line") sb.Append($"<polyline points=\"{line.ToString().Trim()}\" fill=\"none\" stroke=\"#2b6cb0\" stroke-width=\"2\"/>");
        sb.Append($"<text x=\"{L}\" y=\"{H - 8}\" font-family=\"sans-serif\" font-size=\"10\" fill=\"#333\">{X(id)}</text></svg>");
        return sb.ToString();
    }

    private static string X(string s) => System.Security.SecurityElement.Escape(new string(s.Where(ch => XmlConvert.IsXmlChar(ch)).ToArray())) ?? "";
}
