using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace LocalMind.AgentHub.Controls;

/// <summary>A native, keyboard-accessible topology. Dashed links describe configuration;
/// solid links describe a recorded review of another role's output.</summary>
public sealed class CrewFlow : UserControl
{
    private readonly FlowSurface surface = new();
    private const double StageHeight = 360, CardHeight = 120;
    private readonly Canvas cards = new() { Height = StageHeight, MinWidth = 500 };
    private readonly TextBlock scope = Label("", 11, "#8995AB");
    private readonly Dictionary<string, RoleCard> roleCards = [];
    private readonly Dictionary<(string Source, string Target), Button> reviewChips = [];
    private readonly TextBlock legend = new() { Foreground = Brush("#8995AB"), FontSize = 10, Margin = new(18, 4, 18, 10), TextWrapping = TextWrapping.Wrap };
    private readonly Button decision = new()
    {
        IsVisible = false, Margin = new(8, 0, 0, 0), Padding = new(10, 8), CornerRadius = new(9),
        Background = Brush("#2C251C"), BorderBrush = Brush("#C19B63"), BorderThickness = new(1),
        Foreground = Brush("#F1CF9D"), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right,
        HorizontalContentAlignment = HorizontalAlignment.Center
    };
    private HubViewModel? hub;
    private readonly Button configure = new() { Content = "Configure team", FontSize = 11 };

    public CrewFlow()
    {
        scope.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Muted"));
        legend.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Muted"));
        configure.Padding = new Thickness(9, 5); configure.MinHeight = 28; configure.CornerRadius = new CornerRadius(6);
        configure.Bind(BackgroundProperty, this.GetResourceObservable("Pane"));
        configure.Bind(BorderBrushProperty, this.GetResourceObservable("Line"));
        decision.Bind(BackgroundProperty, this.GetResourceObservable("WarnFill"));
        decision.Bind(BorderBrushProperty, this.GetResourceObservable("Warn"));
        decision.Bind(ForegroundProperty, this.GetResourceObservable("Warn"));
        surface.Bind(FlowSurface.DotInkProperty, this.GetResourceObservable("Line"));
        surface.Bind(FlowSurface.ConfigInkProperty, this.GetResourceObservable("Muted"));
        surface.Bind(FlowSurface.ReviewInkProperty, this.GetResourceObservable("Focus"));
        var stage = new Grid { MinWidth = 500, Height = StageHeight };
        stage.Children.Add(surface);
        stage.Children.Add(cards);
        var owner = new Border
        {
            Width = 186, Height = 32, CornerRadius = new(20), Background = Brush("#24211E"),
            BorderBrush = Brush("#66553F"), BorderThickness = new(1),
            Child = new TextBlock { Text = "You · workspace owner", Foreground = Brush("#DBC39D"), FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        owner.Bind(Border.BackgroundProperty, this.GetResourceObservable("Hover"));
        owner.Bind(Border.BorderBrushProperty, this.GetResourceObservable("Line"));
        ((TextBlock)owner.Child!).Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Text"));
        cards.Children.Add(owner);
        Canvas.SetTop(owner, 8);
        cards.SizeChanged += (_, _) => ArrangeCards();
        var header = new Grid { Margin = new(14, 10, 14, 4), ColumnDefinitions = new("*,Auto"), RowDefinitions = new("Auto,Auto"), RowSpacing = 5 };
        var graphTitle = new TextBlock { Text = "Crew workflow", FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        graphTitle.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Text"));
        header.Children.Add(graphTitle);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Children = { configure, decision } };
        Grid.SetColumn(actions, 1); header.Children.Add(actions);
        Grid.SetRow(scope, 1); Grid.SetColumnSpan(scope, 2); header.Children.Add(scope);
        configure.Click += (_, _) => hub?.ShowTeamCommand.Execute(null);
        var scroller = new ScrollViewer { Content = stage, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        decision.Click += async (_, _) => { if (hub != null) await hub.OpenCrewFlowDecisionsAsync(); };
        var layout = new Grid { RowDefinitions = new("Auto,*,Auto") };
        layout.Children.Add(header);
        Grid.SetRow(scroller, 1); layout.Children.Add(scroller);
        var bottom = new StackPanel { Children = { legend } };
        Grid.SetRow(bottom, 2); layout.Children.Add(bottom);
        var frame = new Border { BorderThickness = new(1), CornerRadius = new(8), ClipToBounds = true, Child = layout };
        frame.Bind(Border.BackgroundProperty, this.GetResourceObservable("Canvas"));
        frame.Bind(Border.BorderBrushProperty, this.GetResourceObservable("Line"));
        Content = frame;
        DataContextChanged += (_, _) => AttachHub();
        AttachedToVisualTree += (_, _) => AttachHub();
        DetachedFromVisualTree += (_, _) => { if (hub != null) hub.PropertyChanged -= HubChanged; hub = null; };
    }

    private void AttachHub()
    {
        if (hub != null) hub.PropertyChanged -= HubChanged;
        hub = DataContext as HubViewModel;
        if (hub != null) hub.PropertyChanged += HubChanged;
        Refresh();
    }

    private void HubChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HubViewModel.CrewFlowRoles) or nameof(HubViewModel.CrewFlowScope) or nameof(HubViewModel.CrewFlowExchanges) or nameof(HubViewModel.SelectedTask)
            or nameof(HubViewModel.SelectedProject) or nameof(HubViewModel.HasAttempts) or nameof(HubViewModel.LeadSummary)
            or nameof(HubViewModel.ComposerRecipient) or nameof(HubViewModel.RecipientIndex) or nameof(HubViewModel.ProjectReviews)) Refresh();
    }

    private void Refresh()
    {
        var rows = hub?.CrewFlowRoles ?? [];
        scope.Text = hub?.CrewFlowScope ?? "Open a project to configure its team";
        var recorded = hub?.CrewFlowExchanges ?? [];
        decision.IsVisible = hub?.CrewFlowHasDecision == true;
        decision.Content = hub?.CrewFlowDecisionLabel;
        AutomationProperties.SetName(decision, (hub?.CrewFlowDecisionLabel ?? "") + ". Open pending revisions for review. This does not accept them.");
        ToolTip.SetTip(decision, "Open pending revisions for your decision. Recorded agent reviews are shown separately below.");
        legend.Text = "┄  Team configuration     ━  Recorded review" + (decision.IsVisible ? "     ●  Pending owner decision" : "");
        configure.IsEnabled = hub?.ShowTeamCommand.CanExecute(null) == true;
        foreach (var row in rows)
        {
            if (!roleCards.TryGetValue(row.Role, out var card))
            {
                card = new RoleCard();
                roleCards.Add(row.Role, card);
                cards.Children.Add(card);
                string role = row.Role;
                card.Click += (_, _) => SelectRole(role);
                var message = new MenuItem { Header = "Message this role" };
                message.Click += (_, _) => SelectRole(role);
                var setup = new MenuItem { Header = "Configure team" };
                setup.Click += (_, _) => hub?.ShowTeamCommand.Execute(null);
                var inspect = new MenuItem { Header = "Open current or latest task" };
                inspect.Click += (_, _) => hub?.OpenCrewFlowTask(roleCards[role].TaskId);
                card.InspectItem = inspect;
                card.ContextMenu = new ContextMenu { ItemsSource = new[] { message, inspect, setup } };
                card.KeyDown += (_, e) =>
                {
                    if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
                    var order = hub?.CrewFlowRoles.Select(r => r.Role).ToArray() ?? [];
                    int index = Array.IndexOf(order, role);
                    if (order.Length == 0) return;
                    int next = (index + (e.Key is Key.Left or Key.Up ? -1 : 1) + order.Length) % order.Length;
                    roleCards[order[next]].Focus(); e.Handled = true;
                };
            }
            card.Update(row, hub?.IsCrewFlowRecipient(row.Role) == true);
        }
        foreach (var role in roleCards.Keys.Except(rows.Select(r => r.Role)).ToArray())
        { cards.Children.Remove(roleCards[role]); roleCards.Remove(role); }
        surface.Rows = rows;
        surface.Exchanges = recorded;
        var links = recorded.Where(e => e.Source != e.Target && roleCards.ContainsKey(e.Source) && roleCards.ContainsKey(e.Target))
            .DistinctBy(e => (e.Source, e.Target)).ToDictionary(e => (e.Source, e.Target));
        foreach (var key in reviewChips.Keys.Except(links.Keys).ToArray())
        { cards.Children.Remove(reviewChips[key]); reviewChips.Remove(key); }
        foreach (var (key, exchange) in links)
        {
            if (!reviewChips.TryGetValue(key, out var chip))
            {
                chip = new Button { Content = "Review ↗", Width = 76, Height = 24, Padding = new(5, 1), FontSize = 10,
                    CornerRadius = new(6), Background = Brush("#28213B"), Foreground = Brush("#E0D6FF"),
                    BorderBrush = Brush("#B8AAFF"), BorderThickness = new(1), HorizontalContentAlignment = HorizontalAlignment.Center };
                chip.Bind(BackgroundProperty, this.GetResourceObservable("Selected"));
                chip.Bind(ForegroundProperty, this.GetResourceObservable("Text"));
                chip.Bind(BorderBrushProperty, this.GetResourceObservable("Focus"));
                chip.Click += (_, _) =>
                {
                    if (chip.DataContext is not CrewFlowExchange edge || hub == null) return;
                    hub.SelectCrewRecipient(edge.Target);
                    hub.OpenCrewExchange(edge.TaskId);
                    hub.RevealCrewConversation();
                };
                chip.GotFocus += (_, _) => chip.BringIntoView();
                reviewChips.Add(key, chip); cards.Children.Add(chip);
            }
            chip.DataContext = exchange;
            ToolTip.SetTip(chip, exchange.Label);
            AutomationProperties.SetName(chip, "Open recorded review exchange: " + exchange.Label);
        }
        ArrangeCards();
    }

    private void SelectRole(string role)
    {
        hub?.OpenCrewRole(role);
        Refresh();
    }

    private void ArrangeCards()
    {
        double width = Math.Max(500, cards.Bounds.Width);
        double cardWidth = Math.Min(248, (width - 64) / 2);
        Canvas.SetLeft(cards.Children[0], (width - 186) / 2);
        var rows = surface.Rows;
        surface.Positions.Clear();
        for (int i = 0; i < rows.Count; i++)
        {
            double x = i == 0 ? (width - cardWidth) / 2 : i == 1 ? width / 2 - cardWidth - 24 : width / 2 + 24;
            double y = i == 0 ? 64 : 222;
            var card = roleCards[rows[i].Role]; card.Width = cardWidth;
            Canvas.SetLeft(card, x); Canvas.SetTop(card, y);
            surface.Positions[rows[i].Role] = new(x, y, cardWidth, CardHeight);
        }
        foreach (var (key, chip) in reviewChips)
            if (surface.Positions.TryGetValue(key.Source, out var from) && surface.Positions.TryGetValue(key.Target, out var to))
            {
                var middle = CrewFlowRouting.Review(from, to).Middle;
                Canvas.SetLeft(chip, middle.X - chip.Width / 2);
                Canvas.SetTop(chip, middle.Y - chip.Height / 2);
            }
        surface.InvalidateVisual();
    }

    internal static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    internal static TextBlock Label(string text, double size, string color) => new()
    { Text = text, FontSize = size, Foreground = Brush(color), TextTrimming = TextTrimming.CharacterEllipsis };

    private sealed class RoleCard : Button
    {
        protected override Type StyleKeyOverride => typeof(Button);
        private IDisposable? borderColor, backgroundColor, stateColor;
        private bool recipient, active;
        public string? TaskId { get; private set; }
        public MenuItem? InspectItem { get; set; }
        private readonly TextBlock heading = Label("", 13, "#E5E8F2");
        private readonly TextBlock model = Label("", 10, "#8995AB");
        private readonly TextBlock task = Label("", 11, "#B2BBCE");
        private readonly TextBlock state = Label("", 10, "#70D7BE");
        private readonly TextBlock role = Label("", 9, "#A99BFF");
        private readonly ProviderMark mark = new() { Width = 25, Height = 25 };
        public RoleCard()
        {
            heading.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Text"));
            model.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Muted"));
            task.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Text"));
            role.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Focus"));
            Height = CardHeight; Padding = new(12); CornerRadius = new(11); Background = Brush("#171C27");
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            BorderThickness = new(2); BorderBrush = Brush("#58647A");
            PointerEntered += (_, _) => Accent();
            PointerExited += (_, _) => Accent();
            GotFocus += (_, _) => { Accent(); this.BringIntoView(); };
            LostFocus += (_, _) => Accent();
            var top = new Grid { ColumnDefinitions = new("34,*"), ColumnSpacing = 9 };
            top.Children.Add(new Border { Width = 34, Height = 34, CornerRadius = new(9), Background = Brush("#D4E3DC"), Child = mark });
            var names = new StackPanel { Spacing = 3, Children = { heading, model } };
            Grid.SetColumn(names, 1); top.Children.Add(names);
            Content = new StackPanel { Spacing = 6, Children = { top, task, state, role } };
        }
        public void Update(CrewFlowRole row, bool selected)
        {
            TaskId = row.TaskId;
            if (InspectItem != null) InspectItem.IsEnabled = TaskId != null;
            heading.Text = row.Heading; model.Text = "Configured · " + row.Model; task.Text = row.Task; state.Text = row.Status;
            role.Text = (row.IsLead ? "PROJECT LEAD" : "TEAM MEMBER") + (selected ? " · MESSAGE RECIPIENT" : "");
            mark.Provider = row.Provider;
            recipient = selected; active = row.Active; Accent();
            stateColor?.Dispose();
            stateColor = state.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(row.Active ? "BadgeText" : row.Status.Contains("Failed") ? "ErrorText" : "Muted"));
            ToolTip.SetTip(this, $"{row.Heading} · configured model: {row.Model}\n{row.Task}\n{row.Status}\n{row.Detail}\nSelect to message this role. Right-click for task details or team settings.");
            AutomationProperties.SetName(this, $"{row.Heading}, {row.Model}, {row.Status}, {(row.IsLead ? "project lead" : "team member")}{(selected ? ", selected message recipient" : "")}. Select to message.");
        }
        private void Accent()
        {
            borderColor?.Dispose(); backgroundColor?.Dispose();
            borderColor = this.Bind(BorderBrushProperty, this.GetResourceObservable(IsFocused ? "Text" : recipient ? "Focus" : active ? "BadgeText" : IsPointerOver ? "Muted" : "Line"));
            backgroundColor = this.Bind(BackgroundProperty, this.GetResourceObservable(IsPointerOver ? "Hover" : recipient ? "Selected" : "Pane"));
        }
    }

    private sealed class FlowSurface : Control
    {
        public static readonly StyledProperty<IBrush> DotInkProperty = AvaloniaProperty.Register<FlowSurface, IBrush>("DotInk", Brushes.Gray);
        public static readonly StyledProperty<IBrush> ConfigInkProperty = AvaloniaProperty.Register<FlowSurface, IBrush>("ConfigInk", Brushes.Gray);
        public static readonly StyledProperty<IBrush> ReviewInkProperty = AvaloniaProperty.Register<FlowSurface, IBrush>("ReviewInk", Brushes.Gray);
        static FlowSurface() => AffectsRender<FlowSurface>(DotInkProperty, ConfigInkProperty, ReviewInkProperty);
        public IReadOnlyList<CrewFlowRole> Rows { get; set; } = [];
        public IReadOnlyList<CrewFlowExchange> Exchanges { get; set; } = [];
        public Dictionary<string, Rect> Positions { get; } = [];
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            var dots = GetValue(DotInkProperty);
            for (double x = 10; x < Bounds.Width; x += 19)
                for (double y = 10; y < Bounds.Height; y += 19) context.DrawEllipse(dots, null, new Point(x, y), .7, .7);
            if (Rows.Count == 0) return;
            var owner = new Point(Bounds.Width / 2, 40);
            if (!Positions.TryGetValue(Rows[0].Role, out var lead)) return;
            Curve(context, owner, new(lead.Center.X, lead.Top));
            foreach (var row in Rows.Skip(1))
                if (Positions.TryGetValue(row.Role, out var rect))
                    Curve(context, new(lead.Center.X, lead.Bottom), new(rect.Center.X, rect.Top));
            foreach (var exchange in Exchanges.DistinctBy(e => (e.Source, e.Target)))
            {
                if (exchange.Source == exchange.Target || !Positions.TryGetValue(exchange.Source, out var from) || !Positions.TryGetValue(exchange.Target, out var to)) continue;
                var route = CrewFlowRouting.Review(from, to);
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                { g.BeginFigure(route.Start, false); g.CubicBezierTo(route.Control1, route.Control2, route.End); g.EndFigure(false); }
                var pen = new Pen(GetValue(ReviewInkProperty), 2);
                context.DrawGeometry(null, pen, geometry);
                var direction = new Vector(route.End.X - route.Control2.X, route.End.Y - route.Control2.Y);
                direction /= Math.Max(1, direction.Length);
                var back = route.End - direction * 8;
                var normal = new Vector(-direction.Y, direction.X) * 3;
                context.DrawLine(pen, route.End, back + normal);
                context.DrawLine(pen, route.End, back - normal);
            }
        }
        private void Curve(DrawingContext context, Point start, Point end)
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                double middle = (start.Y + end.Y) / 2;
                g.BeginFigure(start, false); g.CubicBezierTo(new(start.X, middle), new(end.X, middle), end); g.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(GetValue(ConfigInkProperty), 1.3, new DashStyle(new double[] { 4, 5 }, 0)), geometry);
        }
    }
}

public sealed record CrewReviewRoute(Point Start, Point Control1, Point Control2, Point End)
{
    public Point Middle => new((Start.X + 3 * Control1.X + 3 * Control2.X + End.X) / 8,
        (Start.Y + 3 * Control1.Y + 3 * Control2.Y + End.Y) / 8);
}

/// <summary>Review paths stay outside card interiors; chips sit in the inter-row gap.</summary>
public static class CrewFlowRouting
{
    public static CrewReviewRoute Review(Rect from, Rect to)
    {
        double side = to.Center.X >= from.Center.X ? 1 : -1;
        if (Math.Abs(from.Center.Y - to.Center.Y) < 1)
        {
            var start = new Point(side > 0 ? from.Right - 24 : from.Left + 24, from.Top);
            var end = new Point(side > 0 ? to.Left + 24 : to.Right - 24, to.Top);
            return new(start, new(start.X, start.Y - 24), new(end.X, end.Y - 24), end);
        }
        bool down = to.Center.Y > from.Center.Y;
        var source = new Point(from.Center.X + side * from.Width * .26, down ? from.Bottom : from.Top);
        var target = new Point(to.Center.X + side * to.Width * .18, down ? to.Top : to.Bottom);
        double middle = (source.Y + target.Y) / 2;
        return new(source, new(source.X + side * 16, middle), new(target.X + side * 16, middle), target);
    }
}

