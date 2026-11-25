using Avalonia.Controls;

namespace LocalMind.AgentHub;

/// <summary>The crew workspace keeps tab/pane navigation separate from task and message selection.</summary>
public sealed partial class HubViewModel
{
    private string crewHomeTab = "flow";
    private bool crewHomeSplit;
    public string CrewHomeTab
    {
        get => crewHomeTab;
        set
        {
            if (value is not ("flow" or "conversation" or "brief") || value == crewHomeTab) return;
            crewHomeTab = value; NotifyCrewHome();
        }
    }
    public bool CrewFlowPaneVisible => CrewHomeTab == "flow";
    /// <summary>Native TabStrip selection; the existing pane state remains the routing authority.</summary>
    public int CrewHomeTabIndex
    {
        get => CrewHomeTab switch { "conversation" => 1, "brief" => 2, _ => 0 };
        set { if (value is >= 0 and <= 2) CrewHomeTab = value switch { 1 => "conversation", 2 => "brief", _ => "flow" }; }
    }
    public bool CrewBriefPaneVisible => CrewHomeTab == "brief";
    public bool CrewConversationTab => CrewHomeTab == "conversation";
    public bool CrewConversationVisible => crewHomeSplit || CrewConversationTab;
    public int CrewConversationColumn => crewHomeSplit && !CrewConversationTab ? 1 : 0;
    public GridLength CrewConversationWidth => new(crewHomeSplit && !CrewConversationTab ? 360 : 0);
    public string CrewHomeSubtitle => HasProjectRequest ? ProjectRequest : "Assign your team, follow its work, and review what it produces.";
    public void RefreshCrewHomeHeading() => Notify(nameof(CrewHomeSubtitle));
    public void SetCrewHomeWidth(double width)
    {
        bool next = width >= 900;
        if (next == crewHomeSplit) return;
        crewHomeSplit = next; NotifyCrewHome();
    }
    public void RevealCrewConversation()
    {
        // A message target changes the composer. It never opens another workspace view on its own.
        if (center == "overview" && !crewHomeSplit) CrewHomeTab = "conversation";
    }
    public void OpenCrewConversation()
    {
        SetCenter("overview");
        CrewHomeTab = "conversation";
    }
    public void OpenCrewRole(string role)
    {
        SelectCrewFlowRecipient(role);
        if (OverviewVisible) RevealCrewConversation();
        else OpenCrewConversation();
        CrewExchangeOpened?.Invoke();
    }
    private void NotifyCrewHome()
    {
        foreach (string name in new[] { nameof(CrewHomeTab), nameof(CrewHomeTabIndex), nameof(CrewFlowPaneVisible), nameof(CrewBriefPaneVisible),
            nameof(CrewConversationTab), nameof(CrewConversationVisible), nameof(CrewConversationColumn), nameof(CrewConversationWidth), nameof(CrewHomeSubtitle) }) Notify(name);
    }
}
