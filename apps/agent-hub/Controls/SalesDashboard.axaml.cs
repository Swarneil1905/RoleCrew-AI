using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace LocalMind.AgentHub.Controls;

public partial class SalesDashboard : UserControl
{
    private HubViewModel? hub;
    public Button Accept => AcceptButton;

    public SalesDashboard()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (hub != null) hub.PropertyChanged -= OnHub;
            hub = DataContext as HubViewModel;
            if (hub != null) hub.PropertyChanged += OnHub;
        };
        // Dragging or keyboard-resizing the splitter saves the width once, when the owner is done.
        AnalystSplitter.PointerReleased += (_, _) => hub?.SaveLayout();
        AnalystSplitter.KeyUp += (_, _) => hub?.SaveLayout();
    }

    // Closing the analyst, from its own button or the View menu, hands focus back to the document.
    private void OnHub(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HubViewModel.AnalystOpen) && hub is { AnalystOpen: false, DashboardFocused: true })
            Dispatcher.UIThread.Post(FocusDocument, DispatcherPriority.Loaded);
    }

    private void FocusDocument()
    {
        if (Table.IsVisible && Table.SelectedItem != null) FocusRow(Table);
        else if (hub?.SalesPlotVisible == true) Plot.FocusSelection();
        else if (Chart.SelectedItem != null) FocusRow(Chart);
        else Chart.Focus();
    }

    private static void FocusRow(ListBox list)
    {
        list.ScrollIntoView(list.SelectedItem!);
        (list.ContainerFromItem(list.SelectedItem!) as Control ?? list).Focus();
    }

    private void OpenAnswerChart(object? sender, RoutedEventArgs e)
    {
        if (hub != null && sender is Button { DataContext: SalesAnswerRow row })
            hub.TryOpenMessageChart(row.Answer, $"{hub.SalesHeading} · {row.A.Region} · {row.A.AskedOf}");
    }

    private void ShowSourceRow(object? sender, RoutedEventArgs e)
    {
        if (hub == null || sender is not Button { Tag: string cell } || !hub.RevealSourceRow(cell)) return;
        Dispatcher.UIThread.Post(() => FocusRow(Table), DispatcherPriority.Loaded);
    }
}
