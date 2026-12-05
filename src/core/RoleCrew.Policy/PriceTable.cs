using System.Text.Json;

namespace RoleCrew.Policy;

public sealed record BundledPrice(string Input, string Output, string AsOf);

/// <summary>Dated list prices shipped with the app, for models whose provider API publishes none. A model that is not listed has an unknown price.</summary>
public static class PriceTable
{
    private sealed record Row(string Provider, string Prefix, string Input, string Output);
    private static readonly Lazy<(string AsOf, Row[] Rows)> Loaded = new(() =>
    {
        using var stream = typeof(PriceTable).Assembly.GetManifestResourceStream("prices.json")!;
        using var doc = JsonDocument.Parse(stream);
        var rows = doc.RootElement.GetProperty("models").EnumerateArray()
            .Select(m => new Row(m.GetProperty("provider").GetString()!, m.GetProperty("prefix").GetString()!,
                m.GetProperty("input").GetString()!, m.GetProperty("output").GetString()!)).ToArray();
        return (doc.RootElement.GetProperty("asOf").GetString()!, rows);
    });

    /// <summary>Longest matching prefix wins, so gpt-4o-mini is not priced as gpt-4o.</summary>
    public static BundledPrice? Find(string provider, string modelId)
    {
        var (asOf, rows) = Loaded.Value;
        var best = rows.Where(r => r.Provider == provider && modelId.StartsWith(r.Prefix, StringComparison.Ordinal))
            .OrderByDescending(r => r.Prefix.Length).FirstOrDefault();
        return best == null ? null : new(best.Input, best.Output, asOf);
    }
}
