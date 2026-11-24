using Avalonia.Controls;
using Avalonia.Interactivity;
using LocalMind.AgentHub.Core;

namespace LocalMind.AgentHub;

public partial class SalesColumnsDialog : Window
{
    public SalesColumnsDialog() : this("", new("", [])) { }

    public SalesColumnsDialog(string name, SalesHeaders headers)
    {
        InitializeComponent();
        DialogChrome.Apply(this, 520, () => RegionColumn);
        Source.Text = $"{name} · {headers.Sheet}";
        RegionColumn.ItemsSource = RevenueColumn.ItemsSource = headers.Columns;
        RegionColumn.SelectedItem = Suggest(headers, "Region", "Country");
        RevenueColumn.SelectedItem = Suggest(headers, "Revenue", "Sales");
        UpdateSelection();
    }

    private static SalesColumn? Suggest(SalesHeaders headers, params string[] names)
    {
        foreach (string name in names)
        {
            var matches = headers.Columns.Where(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (matches.Length > 0) return matches.Length == 1 ? matches[0] : null;
        }
        return null;
    }

    private void SelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateSelection();

    private void UpdateSelection()
    {
        if (ImportButton == null) return;
        bool same = RegionColumn.SelectedItem != null && Equals(RegionColumn.SelectedItem, RevenueColumn.SelectedItem);
        ImportButton.IsEnabled = !same && RegionColumn.SelectedItem != null && RevenueColumn.SelectedItem != null;
        Problem.Text = same ? "Choose two different columns." : "";
    }

    private void Cancel(object? sender, RoutedEventArgs e) => Close(null);
    private void Import(object? sender, RoutedEventArgs e)
    {
        if (RegionColumn.SelectedItem is SalesColumn region && RevenueColumn.SelectedItem is SalesColumn revenue && region != revenue)
            Close(new SalesMapping(region.Cell, revenue.Cell));
    }
}
