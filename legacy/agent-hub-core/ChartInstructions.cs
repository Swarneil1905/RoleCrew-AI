using System.Text.RegularExpressions;

namespace LocalMind.AgentHub.Core;

/// <summary>Rendering instructions only; this adds no data or access to another role's instructions.</summary>
public static class ChartInstructions
{
    public const string Heading = "Chart output format";
    public static bool Requested(string text) => Regex.IsMatch(text, @"\b(charts?|graphs?|plots?|visuali[sz](?:e|ations?))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    public const string Contract = """
        When the owner's request calls for a chart, include one fenced chart block (opening fence: ```chart) containing valid JSON with these fields: type (bar or line), title (string), unit (string, empty if unspecified), points (array of objects, each with label as a string and value as a finite JSON number). Use 1–50 points, with labels of at most 60 characters. The app opens this data as an interactive chart; do not produce HTML, JavaScript, SVG, external URLs, or executable chart code.
        Start the block with an object shaped like {"type":"bar","title":"Contributions","unit":"","points":[]}. Fill the points array from the actual data. When charting spreadsheet contributions, use one point per amount cell, with the amount cell address as its label. Group-name cells contain text.
        Use only figures present in this packet or calculations you explain from those figures. Name the source and calculation in the accompanying prose. Never invent missing amounts, dates, series, or units. If data is missing, ask for it instead of making a chart. Use a line as a time trend only when dated or ordered period data is supplied; for categorical totals use bars. If the requested chart cannot be represented by this format, explain the limitation. A chart does not verify the model's reasoning.
        """;
}
