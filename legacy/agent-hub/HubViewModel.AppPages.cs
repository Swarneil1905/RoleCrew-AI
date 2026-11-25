using LocalMind.AgentHub.Core;

namespace LocalMind.AgentHub;

public sealed record ShortcutRow(string Action, string Gesture);

/// <summary>Settings and Help: two app-level pages that open over the window without touching the workspace underneath. The selected project, task, revision, source row, recipient and draft stay where they are, so closing a page returns to exactly that.</summary>
public sealed partial class HubViewModel
{
    // --- Which page is open, and where it came from -----------------------------------------------------------------------------
    private string? appPage, helpTopic;
    private string appOrigin = "";
    public string? AppPage => appPage;
    public bool AppPageVisible => appPage != null;
    public bool SettingsVisible => appPage == "settings";
    public bool HelpVisible => appPage == "help";
    public string HelpTopic => helpTopic ?? "start";
    public bool HelpStartVisible => HelpVisible && HelpTopic == "start";
    public bool HelpShortcutsVisible => HelpVisible && HelpTopic == "shortcuts";
    public bool HelpDiagnosticsVisible => HelpVisible && HelpTopic == "diagnostics";
    public bool HelpFeedbackVisible => HelpVisible && HelpTopic == "feedback";
    public bool HelpAboutVisible => HelpVisible && HelpTopic == "about";
    public string AppPageTitle => SettingsVisible ? "Settings" : "Help";
    /// <summary>Names the place Back returns to, fixed when the first page opened. Switching topics or searching does not change it.</summary>
    public string AppPageBackLabel => $"Back to {appOrigin}";
    public event Action? AppPageOpening;
    public event Action<bool>? AppPageClosed;
    public WorkspaceCommand OpenSettingsCommand { get; private set; } = null!;
    public WorkspaceCommand OpenHelpCommand { get; private set; } = null!;
    public WorkspaceCommand CloseAppPageCommand { get; private set; } = null!;
    public WorkspaceCommand ResetSettingsCommand { get; private set; } = null!;
    public WorkspaceCommand ClearSettingsSearchCommand { get; private set; } = null!;
    public WorkspaceCommand ResetPanelLayoutCommand { get; private set; } = null!;

    private string OriginLabel()
    {
        if (!IsWorkspace && Projects.Count == 0) return "welcome";
        if (DashboardFocused) return Sales?.Report?.FileName ?? "the workbook";
        return center switch
        {
            "overview" => CrewHomeTab == "flow" ? "agent flow" : CrewHomeTab == "brief" ? "project brief" : "the conversation",
            "channel" => "the team channel", "inbox" => "the review inbox", "questions" => "questions", "team" => "team and budget", "connections" => "connections",
            "plan" => "plan and graph", "docs" => "documents", "code" => "code changes", "data" => "backup and restore", "replay" => "history replay",
            _ => "the task board",
        };
    }

    private void ShowAppPage(string page, string? topic = null)
    {
        if (appPage == null) { AppPageOpening?.Invoke(); appOrigin = OriginLabel(); } // the first page fixes the origin; later pages and topics never replace it
        appPage = page;
        if (topic != null) helpTopic = topic;
        if (page == "settings") { settingsQuery = ""; settingsStatus = ""; Notify(nameof(SettingsQuery)); Notify(nameof(SettingsStatus)); }
        if (HelpStartVisible) RefreshGuide();
        NotifyAppPage();
    }

    /// <summary>Back and Escape restore the origin; any navigation inside the workspace just closes the page.</summary>
    private void CloseAppPage(bool restore)
    {
        if (appPage == null) return;
        appPage = null;
        NotifyAppPage();
        AppPageClosed?.Invoke(restore);
    }

    private void NotifyAppPage()
    {
        foreach (var n in new[] { nameof(AppPage), nameof(AppPageVisible), nameof(SettingsVisible), nameof(HelpVisible), nameof(HelpTopic), nameof(HelpStartVisible), nameof(HelpShortcutsVisible), nameof(HelpDiagnosticsVisible),
                                  nameof(HelpFeedbackVisible), nameof(HelpAboutVisible), nameof(AppPageTitle), nameof(AppPageBackLabel), nameof(GuideVisible) }) Notify(n);
        NotifySettings();
    }

    // --- Settings: a small set, searchable, applied at once, saved for this profile ------------------------------------------
    private string settingsQuery = "", settingsStatus = "";
    private static readonly (string Id, string Text)[] SettingRows =
    [
        ("theme", "Theme Colors used by every window. System follows Windows, including its high contrast mode. dark light contrast high contrast color colour appearance"),
        ("size", "Text size Scales text and controls in this window. zoom scale font larger bigger magnify 100 125 150 200 display"),
        ("motion", "Reduced motion Follows the Windows animation setting. animation movement"),
        ("project", "Project settings Team, models, budget, recipes and connections belong to the current project or workspace. team model models budget recipe recipes connection connections key setup limits"),
    ];
    public string SettingsQuery
    {
        get => settingsQuery;
        set { if (settingsQuery == value) return; settingsQuery = value ?? ""; NotifySettings(); }
    }
    private bool Shown(string id) => settingsQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .All(term => SettingRows.First(r => r.Id == id).Text.Contains(term, StringComparison.OrdinalIgnoreCase));
    public bool SettingsThemeVisible => Shown("theme");
    public bool SettingsSizeVisible => Shown("size");
    public bool SettingsMotionVisible => Shown("motion");
    public bool SettingsProjectVisible => Shown("project");
    public bool SettingsEmpty => !(SettingsThemeVisible || SettingsSizeVisible || SettingsMotionVisible || SettingsProjectVisible);
    public string SettingsEmptyText => $"No setting matches “{settingsQuery.Trim()}”.";
    public bool ThemeModified => themeChoice != 0;
    public bool SizeModified => scaleChoice != 0;
    public bool AnySettingModified => ThemeModified || SizeModified;
    public string SettingsStatus => settingsStatus;
    public string ReducedMotionText => Motion.Reduced ? "On. Windows animation is off, so this app does not animate." : "Off. Windows animation is on, so this app animates short transitions.";
    public string SettingsScopeText => $"These settings are for this app profile and apply to every workspace. Saved in {AppSettingsStore.FilePath}.";

    private void NotifySettings()
    {
        foreach (var n in new[] { nameof(SettingsThemeVisible), nameof(SettingsSizeVisible), nameof(SettingsMotionVisible), nameof(SettingsProjectVisible), nameof(SettingsEmpty), nameof(SettingsEmptyText),
                                  nameof(ThemeModified), nameof(SizeModified), nameof(AnySettingModified), nameof(SettingsStatus), nameof(ThemeChoice), nameof(ScaleChoice), nameof(AppearanceNote) }) Notify(n);
        RaiseCommands();
    }

    /// <summary>Called once at start, before any window shows. The profile's saved choices apply; a <c>--theme</c> or <c>--scale</c> given on the command line wins for this run only.</summary>
    public void InitAppearance()
    {
        var saved = AppSettingsStore.Load();
        string theme = LaunchOptions.Theme is { } t ? Appearance.ThemeNames.FirstOrDefault(n => n.Equals(t, StringComparison.OrdinalIgnoreCase) || n.StartsWith(t, StringComparison.OrdinalIgnoreCase)) ?? "System" : saved.Theme;
        double scale = LaunchOptions.Scale ?? saved.TextSize;
        themeChoice = Math.Max(0, Array.IndexOf(Appearance.ThemeNames, theme));
        scaleChoice = Math.Max(0, Array.IndexOf(Appearance.Scales, scale));
        ApplyAppearance(persist: false);
    }

    private void SaveSettings()
    {
        bool ok = AppSettingsStore.Save(new(Appearance.ThemeNames[themeChoice], Appearance.Scales[scaleChoice]));
        settingsStatus = ok ? "Saved for this profile." : $"The change is applied, but it could not be saved ({AppSettingsStore.FilePath}). Check that the folder is writable.";
    }

    // --- View: each checkmark reads the same state the pane is drawn from ---------------------------------------------------------
    /// <summary>Task details exist beside the board and the other work views. Agent flow shows the conversation beside the graph, and a dashboard has its own header route.</summary>
    public bool TaskDetailsApply => center != "overview" && !DashboardFocused;
    public bool ExplorerChecked => ProjectsVisible;
    public bool DetailsChecked => InspectorVisible;
    public bool AnalystChecked => DashboardFocused && AnalystOpen;
    private void NotifyViewState() { foreach (var n in new[] { nameof(TaskDetailsApply), nameof(ExplorerChecked), nameof(DetailsChecked), nameof(AnalystChecked) }) Notify(n); }

    // --- Help: shortcuts built from the gesture table the window binds, and the version that is running -------------------
    public static readonly IReadOnlyDictionary<string, string> ShortcutLabels = new Dictionary<string, string>
    {
        ["Open"] = "Open legacy file (read-only)", ["Menu"] = "Find command", ["New"] = "New workspace", ["OpenWorkspace"] = "Open workspace", ["Refresh"] = "Refresh", ["Settings"] = "Settings",
        ["Projects"] = "Explorer", ["Details"] = "Task details", ["Analyst"] = "Analyst panel", ["Blocker"] = "Go to the blocker", ["Back"] = "Back", ["NewTask"] = "New task",
        ["AskBuilder"] = "Preview builder draft", ["AskReviewer"] = "Preview reviewer request", ["Accept"] = "Review decision", ["RequestChanges"] = "Request changes", ["RequireReview"] = "Toggle review requirement",
        ["Assign"] = "Assign owner", ["AddPrerequisite"] = "Add prerequisite", ["ShowBoard"] = "Task board", ["ShowInbox"] = "Review inbox", ["ShowChannel"] = "Team channel", ["ShowQuestions"] = "Questions",
        ["MoveOpen"] = "Move task to Open", ["MoveActive"] = "Move task to In progress", ["MoveDone"] = "Move task to Done", ["MoveCancelled"] = "Move task to Cancelled",
    };
    public IReadOnlyList<ShortcutRow> ShortcutRows => [.. Shortcuts.For(OperatingSystem.IsMacOS()).Select(g => new ShortcutRow(ShortcutLabels.GetValueOrDefault(g.Key, g.Key), Shortcuts.Label(g.Value))).OrderBy(r => r.Action)];
    public string AboutVersion => $"RoleCrew AI {BuildVersion}";
    public string AboutDetails => $"Running from {AppContext.BaseDirectory}\nProfile folder {LaunchOptions.DataRoot}\n.NET {Environment.Version} on {System.Runtime.InteropServices.RuntimeInformation.OSDescription}";
    public string DiagnosticsHint => IsWorkspace ? "The report is built from the open workspace and saved on this computer. Nothing is sent." : "Open a workspace to build a diagnostics report. Until then there is nothing to preview.";
    public bool HasWorkspaceForHelp => IsWorkspace;

    private void InitAppPages()
    {
        OpenSettingsCommand = new(_ => true, _ => { ShowAppPage("settings"); return Task.CompletedTask; });
        OpenHelpCommand = new(_ => true, p => { ShowAppPage("help", p as string ?? "start"); return Task.CompletedTask; });
        CloseAppPageCommand = new(_ => appPage != null, _ => { CloseAppPage(restore: true); return Task.CompletedTask; });
        ResetSettingsCommand = new(_ => AnySettingModified, _ => { themeChoice = 0; scaleChoice = 0; ApplyAppearance(persist: true); return Task.CompletedTask; });
        ClearSettingsSearchCommand = new(_ => settingsQuery.Length > 0, _ => { SettingsQuery = ""; Notify(nameof(SettingsQuery)); return Task.CompletedTask; });
        ResetPanelLayoutCommand = new(_ => IsWorkspace, _ =>
        {
            // Sizes and visibility only. The selected view, filters and saved views, the revision on screen, its decision and any draft are not layout.
            projectsWidth = 240; inspectorSetting = 280; analystWidth = 400; analystOpen = true; showProjects = true; showInspector = !narrow;
            Layout(); Notify(nameof(ProjectsWidth)); Notify(nameof(ProjectsColumn)); Notify(nameof(InspectorWidth)); Notify(nameof(InspectorGridColumn));
            SaveLayout();
            return Task.CompletedTask;
        });
        commands = [.. commands, OpenSettingsCommand, OpenHelpCommand, CloseAppPageCommand, ResetSettingsCommand, ClearSettingsSearchCommand, ResetPanelLayoutCommand];
    }
}
