using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace LocalMind.AgentHub.Controls;

/// <summary>A native button with a preview of the actual chart data. Enter and Space open via the host's existing handler.</summary>
public sealed class ChartAttachment : Button
{
    protected override Type StyleKeyOverride => typeof(Button);
    public static readonly StyledProperty<ChartMessagePreview?> PreviewProperty = AvaloniaProperty.Register<ChartAttachment, ChartMessagePreview?>(nameof(Preview));
    public ChartMessagePreview? Preview { get => GetValue(PreviewProperty); set => SetValue(PreviewProperty, value); }
    public ChartAttachment()
    {
        Padding = new Thickness(12); CornerRadius = new CornerRadius(9); BorderThickness = new Thickness(1);
        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        this.Bind(BackgroundProperty, this.GetResourceObservable("Selected"));
        this.Bind(BorderBrushProperty, this.GetResourceObservable("Focus"));
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PreviewProperty) ShowPreview();
    }
    private void ShowPreview()
    {
        if (Preview is not { Chart: { } chart } preview) { Content = null; return; }
        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("84,*"), ColumnSpacing = 12 };
        var canvas = new Canvas { Width = 84, Height = 44, IsHitTestVisible = false, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        const double left = 3, top = 3, width = 78, height = 38;
        Point P(ChartPreviewMark mark) => new(left + mark.X * width, top + mark.Y * height);
        var zero = new Line { StartPoint = new(left, top + preview.Zero * height), EndPoint = new(left + width, top + preview.Zero * height), StrokeThickness = 1 };
        zero.Bind(Shape.StrokeProperty, zero.GetResourceObservable("Muted")); canvas.Children.Add(zero);
        for (int i = 0; i < preview.Marks.Count; i++)
        {
            var mark = preview.Marks[i]; var point = P(mark);
            if (chart.Kind == "bar")
            {
                double barWidth = Math.Max(1, width / preview.Marks.Count * .64);
                var bar = new Rectangle { Width = barWidth, Height = Math.Max(1, Math.Abs(mark.Y - preview.Zero) * height) };
                bar.Bind(Shape.FillProperty, bar.GetResourceObservable("Focus"));
                Canvas.SetLeft(bar, point.X - barWidth / 2); Canvas.SetTop(bar, top + Math.Min(mark.Y, preview.Zero) * height); canvas.Children.Add(bar);
            }
            else
            {
                if (i > 0) { var line = new Line { StartPoint = P(preview.Marks[i - 1]), EndPoint = point, StrokeThickness = 2 }; line.Bind(Shape.StrokeProperty, line.GetResourceObservable("Focus")); canvas.Children.Add(line); }
                var dot = new Ellipse { Width = 4, Height = 4 }; dot.Bind(Shape.FillProperty, dot.GetResourceObservable("Focus"));
                Canvas.SetLeft(dot, point.X - 2); Canvas.SetTop(dot, point.Y - 2); canvas.Children.Add(dot);
            }
        }
        var text = new StackPanel { Spacing = 4 };
        text.Children.Add(new TextBlock { Text = chart.Title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
        var caption = new TextBlock { Text = $"{(chart.Kind == "line" ? "Line" : "Bar")} chart · {chart.Points.Count} points · Open ↗", FontSize = 11, TextWrapping = TextWrapping.Wrap };
        caption.Bind(TextBlock.ForegroundProperty, caption.GetResourceObservable("Focus")); text.Children.Add(caption);
        layout.Children.Add(canvas); layout.Children.Add(text); Grid.SetColumn(text, 1); Content = layout;
        AutomationProperties.SetName(this, $"Open model chart: {chart.Title}. {chart.Kind}, {chart.Points.Count} points.");
        ToolTip.SetTip(this, chart.Title + ". Values supplied by the model; open to inspect each point.");
    }
}
