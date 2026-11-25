using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;

namespace LocalMind.AgentHub.Controls;

/// <summary>A categorical plot of the same immutable figures as the source table. No inferred time axis.</summary>
public sealed class SalesPlot : UserControl
{
    private static string AxisValue(double value)
    {
        double magnitude = Math.Abs(value);
        foreach (var (scale, suffix) in new[] { (1e12, "T"), (1e9, "B"), (1e6, "M"), (1e3, "K") })
            if (magnitude >= scale) return (value / scale).ToString("0.##", CultureInfo.InvariantCulture) + suffix;
        return value != 0 && magnitude < .01 ? value.ToString("0.##E+0", CultureInfo.InvariantCulture) : value.ToString("0.##", CultureInfo.InvariantCulture);
    }
    private readonly Canvas plot = new() { Height = 224 };
    private readonly ScrollViewer scroll;
    private readonly List<Button> points = [];
    private readonly TextBlock pageLabel = new() { FontSize = 11, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly Button previous = new() { Content = "‹", Padding = new Thickness(8, 2) };
    private readonly Button next = new() { Content = "›", Padding = new Thickness(8, 2) };
    private HubViewModel? hub;

    public SalesPlot()
    {
        scroll = new ScrollViewer { Content = plot, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
        var pager = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 6 };
        pageLabel.Bind(TextBlock.ForegroundProperty, pageLabel.GetResourceObservable("Muted"));
        AutomationProperties.SetName(previous, "Previous groups");
        AutomationProperties.SetName(next, "Next groups");
        AutomationProperties.SetLiveSetting(pageLabel, AutomationLiveSetting.Polite);
        previous.Click += (_, _) => hub?.SetSalesPlotPage(hub.SalesPlotPage - 1);
        next.Click += (_, _) => hub?.SetSalesPlotPage(hub.SalesPlotPage + 1);
        pager.Children.Add(pageLabel); pager.Children.Add(previous); pager.Children.Add(next);
        Grid.SetColumn(previous, 1); Grid.SetColumn(next, 2);
        layout.Children.Add(pager); layout.Children.Add(scroll); Grid.SetRow(scroll, 1);
        Content = layout;
        Height = 276;
        DataContextChanged += (_, _) =>
        {
            if (hub != null) hub.PropertyChanged -= Changed;
            hub = DataContext as HubViewModel;
            if (hub != null) hub.PropertyChanged += Changed;
            Rebuild();
        };
        SizeChanged += (_, _) => Rebuild();
    }

    private void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HubViewModel.SalesPlotRows)) scroll.Offset = default;
        if (e.PropertyName is nameof(HubViewModel.SalesRows) or nameof(HubViewModel.SalesPlotRows) or nameof(HubViewModel.SalesChartMode)) Rebuild();
        else if (e.PropertyName == nameof(HubViewModel.SelectedSalesRow)) SelectPoint();
    }

    public void FocusSelection()
    {
        if (hub?.SelectedSalesRow is { } row && !points.Any(p => ReferenceEquals(p.Tag, row)))
            hub.SetSalesPlotPage(hub.SalesRows.ToList().IndexOf(row) / HubViewModel.SalesPlotPageSize);
        var index = hub?.SelectedSalesRow is { } selected ? points.FindIndex(b => ReferenceEquals(b.Tag, selected)) : 0;
        if (points.Count > 0) FocusPoint(Math.Max(0, index));
    }

    private void FocusPoint(int index)
    {
        var point = points[index];
        point.Focus();
        point.BringIntoView();
    }

    private void SelectPoint()
    {
        bool selectionOnPage = points.Any(p => ReferenceEquals(p.Tag, hub?.SelectedSalesRow));
        foreach (var point in points)
        {
            bool selected = ReferenceEquals(point.Tag, hub?.SelectedSalesRow);
            point.Classes.Set("selected", selected);
            point.Content = selected ? "●" : "";
            // A single tab stop enters the chart; arrows reach every figure, even off screen.
            point.IsTabStop = selected || (!selectionOnPage && ReferenceEquals(point, points[0]));
        }
    }

    private void Rebuild()
    {
        plot.Children.Clear(); points.Clear();
        pageLabel.Text = hub?.SalesPlotPageLabel ?? "No figures";
        previous.IsEnabled = hub?.SalesPlotHasPrevious == true;
        next.IsEnabled = hub?.SalesPlotHasNext == true;
        if (hub == null || hub.SalesRows.Count == 0) return;
        var rows = hub.SalesPlotRows;
        double width = Math.Max(Math.Max(320, Bounds.Width - 4), 100 + rows.Count * 104);
        plot.Width = width;
        const double left = 80, top = 20, bottom = 168;
        double min = Math.Min(0, hub.SalesRows.Min(r => (double)r.Total.Total));
        double max = Math.Max(0, hub.SalesRows.Max(r => (double)r.Total.Total));
        // All-zero data still has a visible, honest zero baseline.
        if (max == min) max = 1;
        double Y(double value) => bottom - (value - min) / (max - min) * (bottom - top);
        double X(int i) => rows.Count == 1 ? (left + width - 30) / 2 : left + 24 + i * (width - left - 78) / (rows.Count - 1);
        void Rule(double value, bool zero)
        {
            var line = new Line { StartPoint = new(left, Y(value)), EndPoint = new(width - 16, Y(value)), StrokeThickness = zero ? 1.5 : 1 };
            line.Bind(Shape.StrokeProperty, line.GetResourceObservable(zero ? "Muted" : "Line"));
            plot.Children.Add(line);
            var label = new TextBlock { Text = AxisValue(value), FontSize = 11, Width = 72,
                TextAlignment = TextAlignment.Right };
            ToolTip.SetTip(label, value.ToString("R", CultureInfo.InvariantCulture));
            label.Bind(TextBlock.ForegroundProperty, label.GetResourceObservable("Muted"));
            Canvas.SetLeft(label, 0); Canvas.SetTop(label, Y(value) - 8); plot.Children.Add(label);
        }
        Rule(0, true);
        if (min < 0) Rule(min, false);
        if (max > 0) Rule(max, false);
        if (hub.SalesChartMode == "Connected comparison")
        {
            var geometry = new StreamGeometry();
            using (var drawing = geometry.Open())
            {
                drawing.BeginFigure(new Point(X(0), Y(0)), true);
                for (int i = 0; i < rows.Count; i++) drawing.LineTo(new Point(X(i), Y((double)rows[i].Total.Total)));
                drawing.LineTo(new Point(X(rows.Count - 1), Y(0)));
                drawing.EndFigure(true);
            }
            var area = new Avalonia.Controls.Shapes.Path { Data = geometry, Opacity = .12, IsHitTestVisible = false };
            area.Bind(Shape.FillProperty, area.GetResourceObservable("Focus"));
            plot.Children.Add(area);
            for (int i = 1; i < rows.Count; i++)
            {
                var line = new Line { StartPoint = new(X(i - 1), Y((double)rows[i - 1].Total.Total)),
                    EndPoint = new(X(i), Y((double)rows[i].Total.Total)), StrokeThickness = 2 };
                line.Bind(Shape.StrokeProperty, line.GetResourceObservable("Focus"));
                plot.Children.Add(line);
            }
        }
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i]; int index = hub.SalesPlotStart + i;
            string detail = $"{row.Region}\n{hub.SourceRevenueHeader}: {row.ExactValue}\n{row.RowCount} · revision {row.Revision}";
            var point = new Button { Width = 24, Height = 24, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), Tag = row };
            point.Classes.Add("plotPoint");
            AutomationProperties.SetName(point, row.AutomationName + ". Use arrow keys to choose a figure; Enter opens its source rows.");
            ToolTip.SetTip(point, detail);
            point.Click += (_, _) => hub.SelectedSalesRow = row;
            point.KeyDown += (_, e) =>
            {
                int next = e.Key switch { Key.Left or Key.Up => Math.Max(0, index - 1), Key.Right or Key.Down => Math.Min(hub.SalesRows.Count - 1, index + 1), Key.Home => 0, Key.End => hub.SalesRows.Count - 1, _ => -1 };
                if (next < 0) return;
                hub.SelectedSalesRow = hub.SalesRows[next];
                FocusSelection(); e.Handled = true;
            };
            Canvas.SetLeft(point, X(i) - 12); Canvas.SetTop(point, Y((double)row.Total.Total) - 12);
            plot.Children.Add(point); points.Add(point);
            var label = new TextBlock { Text = row.Region, Width = 98, TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 11 };
            ToolTip.SetTip(label, row.Region);
            label.Bind(TextBlock.ForegroundProperty, label.GetResourceObservable("Muted"));
            Canvas.SetLeft(label, X(i) - 49); Canvas.SetTop(label, 190); plot.Children.Add(label);
        }
        SelectPoint();
    }
}
