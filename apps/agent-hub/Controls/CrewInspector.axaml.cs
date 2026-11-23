using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using System.Collections.Specialized;

namespace LocalMind.AgentHub.Controls;

public partial class CrewInspector : UserControl
{
    private HubViewModel? subscribedHub;
    private bool follow = true, scrollQueued;
    private Control? previewOrigin;
    private string? previewScope;
    public CrewInspector()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (subscribedHub != null)
            {
                subscribedHub.CrewExchangeOpened -= ShowChat;
                subscribedHub.CrewMessages.CollectionChanged -= FeedChanged;
                subscribedHub.AttemptRows.CollectionChanged -= FeedChanged;
                subscribedHub.PreviewShown -= ShowContextPreview;
                subscribedHub.SentFocusRequested -= RestoreContextFocus;
                subscribedHub.DecisionFocusRequested -= FocusReviewDecision;
            }
            subscribedHub = DataContext as HubViewModel;
            if (subscribedHub != null)
            {
                subscribedHub.InitializeCrewChat(); subscribedHub.CrewExchangeOpened += ShowChat;
                subscribedHub.CrewMessages.CollectionChanged += FeedChanged;
                subscribedHub.AttemptRows.CollectionChanged += FeedChanged;
                subscribedHub.PreviewShown += ShowContextPreview;
                subscribedHub.SentFocusRequested += RestoreContextFocus;
                subscribedHub.DecisionFocusRequested += FocusReviewDecision;
                QueueScroll();
            }
        };
        CrewTranscript.ScrollChanged += (_, e) =>
        {
            bool atEnd = CrewTranscript.Offset.Y + CrewTranscript.Viewport.Height >= CrewTranscript.Extent.Height - 4;
            if (e.OffsetDelta.Y < 0 && !atEnd) follow = false;
            else if (atEnd && e.OffsetDelta.Y > 0) follow = true;
        };
    }
    private void FeedChanged(object? sender, NotifyCollectionChangedEventArgs e) { if (follow) QueueScroll(); }
    private void QueueScroll()
    {
        if (scrollQueued) return;
        scrollQueued = true;
        Dispatcher.UIThread.Post(() => { scrollQueued = false; if (follow) CrewTranscript.ScrollToEnd(); }, DispatcherPriority.Loaded);
    }
    private void ShowChat() { InspectorTabs.SelectedIndex = 0; follow = true; QueueScroll(); }
    private void FocusReviewDecision()
    {
        if (subscribedHub is not { OverviewVisible: true, CrewInspectorTabIndex: 2, CanDecide: true } hub) return;
        string scope = hub.CrewScopeKey;
        string? output = hub.Review?.OutputId;
        Dispatcher.UIThread.Post(() =>
        {
            if (subscribedHub != hub || hub.CrewScopeKey != scope || hub.Review?.OutputId != output || !hub.OverviewVisible || hub.CrewInspectorTabIndex != 2 || !hub.CanDecide) return;
            CrewAcceptRevision.BringIntoView();
            CrewAcceptRevision.Focus();
        }, DispatcherPriority.Loaded);
    }
    private void ShowContextPreview()
    {
        if (subscribedHub is not { BoardVisible: false, HasPreview: true } hub) return;
        string? task = hub.SelectedTask?.Id;
        string scope = previewScope = hub.CrewScopeKey;
        var focus = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        previewOrigin = focus == ContextReviewerPreview ? ContextReviewerPreview : ContextBuilderPreview;
        if (!hub.OverviewVisible) hub.OpenCrewConversation(); else hub.RevealCrewConversation();
        InspectorTabs.SelectedIndex = 1;
        Dispatcher.UIThread.Post(() =>
        {
            if (subscribedHub != hub || hub.CrewScopeKey != scope || hub.SelectedTask?.Id != task || !hub.OverviewVisible || !hub.HasPreview) return;
            ContextPreviewBox.BringIntoView();
            if (ContextSendButton.IsEnabled) ContextSendButton.Focus();
            else if (ContextConsentButton.IsVisible && ContextConsentButton.IsEnabled) ContextConsentButton.Focus();
            else ContextBuilderPreview.Focus();
        }, DispatcherPriority.Loaded);
    }
    private void RestoreContextFocus()
    {
        if (subscribedHub is not { OverviewVisible: true } hub || hub.CrewScopeKey != previewScope) return;
        var manager = TopLevel.GetTopLevel(this)?.FocusManager;
        var focus = manager?.GetFocusedElement();
        if (focus != null && focus != ContextSendButton && focus != ContextConsentButton) return;
        string? task = hub.SelectedTask?.Id;
        string scope = hub.CrewScopeKey;
        Dispatcher.UIThread.Post(() =>
        {
            if (subscribedHub != hub || !hub.OverviewVisible || hub.CrewScopeKey != scope || hub.SelectedTask?.Id != task) return;
            var now = manager?.GetFocusedElement();
            if (now == null || now == focus) (previewOrigin ?? ContextBuilderPreview).Focus();
        }, DispatcherPriority.Loaded);
    }
    private void OpenChart(object? sender, RoutedEventArgs e)
    {
        if (DataContext is HubViewModel hub && sender is Control { DataContext: ChannelRow row }) hub.TryOpenMessageChart(row.Text, $"{row.Task} · {row.Who}");
    }
    private void Everyone(object? sender, RoutedEventArgs e)
    {
        if (DataContext is HubViewModel hub) hub.SelectCrewRecipient("everyone");
    }
    private void OpenExchange(object? sender, RoutedEventArgs e)
    {
        if (DataContext is HubViewModel hub && sender is Control { DataContext: ChannelRow row }) hub.OpenCrewExchange(row.Message.TaskId);
    }
}
