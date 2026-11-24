using System.Text;
using System.Xml.Linq;
using Avalonia.Input;
using LocalMind.AgentHub;
using LocalMind.AgentHub.Core;

/// <summary>Day 14: app settings that persist per profile, Help and Settings that return to the exact place they opened from, View checkmarks that tell the truth, and a palette that offers the same destinations.</summary>
internal static class CheckpointX
{
    private static string Id() => Guid.NewGuid().ToString("N");
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    public static async Task Run(string folder)
    {
        string original = LaunchOptions.DataRoot;
        try
        {
            Settings(Path.Combine(folder, "profiles"));
            await Pages(folder);
            Shortcuts_();
            MenuStructure();
        }
        finally { LaunchOptions.Parse(["--profile", original]); Appearance.Apply(Appearance.Dark, 1.0); }
    }

    // --- Settings: defaults, save, restart, another profile, an old or damaged file, reset, search -----------------------------------
    private static void Settings(string profiles)
    {
        string a = Path.Combine(profiles, "a"), b = Path.Combine(profiles, "b");
        LaunchOptions.Parse(["--profile", a]);
        Check(AppSettingsStore.Load() == AppSettings.Default && !File.Exists(AppSettingsStore.FilePath), "a profile with no settings file gets the existing defaults and nothing is written to read it");

        var hub = new HubViewModel();
        hub.InitAppearance();
        Check(hub.ThemeChoice == 0 && hub.ScaleChoice == 0 && !hub.AnySettingModified && Appearance.CurrentScale == 1.0, "a first start shows System at 100% and marks nothing as changed");
        hub.ThemeChoice = 2; hub.ScaleChoice = 3;
        Check(Appearance.CurrentName == "Light" && Appearance.CurrentScale == 2.0 && hub.ThemeModified && hub.SizeModified && hub.SettingsStatus == "Saved for this profile.",
              "choosing a theme and a text size applies them at once and says they were saved");
        Check(AppSettingsStore.Load() == new AppSettings("Light", 2.0), "the choice is stored in the active profile's settings file");

        var restarted = new HubViewModel();
        restarted.InitAppearance();
        Check(restarted.ThemeChoice == 2 && restarted.ScaleChoice == 3 && Appearance.CurrentName == "Light" && Appearance.CurrentScale == 2.0, "a restart applies the saved theme and text size before anything is shown");

        LaunchOptions.Parse(["--profile", b]);
        var other = new HubViewModel();
        other.InitAppearance();
        Check(other.ThemeChoice == 0 && other.ScaleChoice == 0 && Appearance.CurrentName != "Light" && Appearance.CurrentScale == 1.0, "a second profile has its own settings and starts from the defaults");

        LaunchOptions.Parse(["--profile", a]);
        File.WriteAllText(AppSettingsStore.FilePath, """{"Theme":"Neon","TextSize":7}""");
        Check(AppSettingsStore.Load() == AppSettings.Default, "a value this build does not offer falls back to the default");
        File.WriteAllText(AppSettingsStore.FilePath, "{}");
        Check(AppSettingsStore.Load() == AppSettings.Default, "an old profile file without these settings gets the defaults");
        File.WriteAllText(AppSettingsStore.FilePath, "not json");
        Check(AppSettingsStore.Load() == AppSettings.Default, "a damaged file never stops the window from starting");

        File.WriteAllText(AppSettingsStore.FilePath, """{"Theme":"Dark","TextSize":1.25}""");
        var pinned = new HubViewModel();
        pinned.InitAppearance();
        Check(pinned.ThemeChoice == 1 && pinned.ScaleChoice == 1, "a saved Dark at 125% is read back by name and by size");

        pinned.ResetSettingsCommand.Execute(null);
        Check(pinned.ThemeChoice == 0 && pinned.ScaleChoice == 0 && AppSettingsStore.Load() == AppSettings.Default && !pinned.AnySettingModified && !pinned.ResetSettingsCommand.CanExecute(null),
              "reset restores this profile's defaults, saves them and has nothing left to reset");

        pinned.SettingsQuery = "zoom";
        Check(pinned.SettingsSizeVisible && !pinned.SettingsThemeVisible && !pinned.SettingsEmpty, "searching zoom leads to the text size control");
        pinned.SettingsQuery = "contrast";
        Check(pinned.SettingsThemeVisible && !pinned.SettingsSizeVisible, "searching contrast leads to the theme control");
        pinned.SettingsQuery = "text size";
        Check(pinned.SettingsSizeVisible && !pinned.SettingsThemeVisible, "every word of a search has to match, so text size finds one control");
        pinned.SettingsQuery = "qwxz";
        Check(pinned.SettingsEmpty && pinned.SettingsEmptyText == "No setting matches “qwxz”." && pinned.ClearSettingsSearchCommand.CanExecute(null), "a search with no result says so and offers a way back to all settings");
        pinned.ClearSettingsSearchCommand.Execute(null);
        Check(pinned.SettingsQuery == "" && pinned.SettingsThemeVisible && pinned.SettingsSizeVisible && pinned.SettingsMotionVisible && pinned.SettingsProjectVisible && !pinned.SettingsEmpty, "showing all settings clears the search and every row returns");

        string blocker = Path.Combine(profiles, "blocker");
        File.WriteAllText(blocker, "a file where a folder would have to be");
        LaunchOptions.Parse(["--profile", Path.Combine(blocker, "profile")]);
        pinned.ThemeChoice = 3;
        Check(Appearance.CurrentName == "High contrast" && pinned.SettingsStatus.Contains("could not be saved"), "a profile that cannot be written still applies the change and says it will not survive a restart");
        pinned.ResetSettingsCommand.Execute(null);
        LaunchOptions.Parse(["--profile", a]);
    }

    // --- Settings and Help over a workbook: the origin, the draft, the ledger, and what closes a page --------------------------------
    private static async Task Pages(string folder)
    {
        await using var b = await CheckpointI.NewBench(folder);
        byte[] csv = Encoding.UTF8.GetBytes("Country,Sales\nFrance,120.50\nGermany,1017338\nFrance,-20\nGermany,13815\n");
        await b.W.ImportSalesAsync(b.Db, Id(), b.Project, "ledger.csv", csv, columns: new("A1", "B1"));
        string layouts = Path.Combine(folder, "layouts");
        var hub = CheckpointK.NewHub(b.W, layouts);
        int opening = 0; var closed = new List<bool>();
        hub.AppPageOpening += () => opening++;
        hub.AppPageClosed += restore => closed.Add(restore);
        await hub.OpenAsync(b.Db, "Atlas");
        await hub.OpenDeliverableAsync(hub.Deliverables[0].TaskId);
        await CheckpointJ.Until(() => hub.SalesRows.Count == 2);
        await CheckpointJ.Until(() => hub.CanDecide);
        hub.SelectedSalesRow = hub.SalesRows.Single(r => r.Region == "Germany");
        hub.RevealSourceRow("B5");
        hub.SalesQuestion = "Why is B5 so small?";
        string revision = hub.DashboardRevision, state = hub.DashboardState, task = hub.SelectedTask!.Id;
        long events = EventCount(b.Db);

        await hub.OpenSettingsCommand.RunAsync();
        Check(hub.AppPageVisible && hub.SettingsVisible && hub.AppPageBackLabel == "Back to ledger.csv" && opening == 1, "Settings opened from a workbook names that workbook as the place Back returns to");
        Check(hub.DashboardFocused && hub.SelectedSourceRow?.Address == "B5" && hub.SelectedSalesRow?.Region == "Germany" && hub.SalesQuestion == "Why is B5 so small?" && hub.SelectedTask?.Id == task && hub.DashboardRevision == revision && hub.DashboardState == state,
              "while Settings is open the workbook keeps its region, source row, revision, decision state and the unsent question");
        hub.SettingsQuery = "zoom";
        await hub.OpenHelpCommand.RunAsync("shortcuts");
        await hub.OpenHelpCommand.RunAsync("about");
        Check(hub.HelpVisible && !hub.SettingsVisible && hub.AppPageBackLabel == "Back to ledger.csv" && opening == 1, "searching settings and switching to Help topics never replaces the origin");
        Check(hub.AboutVersion == "RoleCrew AI " + HubViewModel.BuildVersion && hub.AboutDetails.Contains(LaunchOptions.DataRoot), "About shows the version that is running and where its profile lives");
        await hub.OpenHelpCommand.RunAsync("diagnostics");
        Check(hub.HelpDiagnosticsVisible && hub.PreviewDiagnosticsCommand.CanExecute(null) && !hub.DiagnosticsHint.Contains("Open a workspace"), "Help → Diagnostics opens the report preview and its opt-in controls");
        await hub.OpenHelpCommand.RunAsync("start");
        Check(hub.GuideVisible && hub.IsWorkspace && !hub.IsDemo && hub.TutorialStatus == "" && hub.StartTutorialCommand.CanExecute(null), "Getting started leaves the workspace in place and starts nothing until the tutorial is chosen");

        await hub.CloseAppPageCommand.RunAsync();
        Check(!hub.AppPageVisible && closed.SequenceEqual([true]), "Back closes the page and asks the window to restore focus to where it was");
        Check(hub.DashboardFocused && hub.SelectedSourceRow?.Address == "B5" && hub.SalesQuestion == "Why is B5 so small?" && hub.DashboardState == state && EventCount(b.Db) == events,
              "after Back the same source cell, question and decision state remain, and opening the pages wrote nothing to the project ledger");

        await hub.OpenSettingsCommand.RunAsync();
        await hub.ShowBoardCommand.RunAsync();
        Check(!hub.AppPageVisible && closed.SequenceEqual([true, false]) && hub.BoardVisible, "going to another view closes the page without pulling focus back to the old place");

        // A conversation: recipient and draft.
        await hub.ShowOverviewCommand.RunAsync();
        hub.InstructionText = "A draft I have not sent";
        hub.RecipientIndex = 1;
        int recipient = hub.RecipientIndex;
        await hub.OpenSettingsCommand.RunAsync();
        Check(hub.AppPageBackLabel is "Back to agent flow" or "Back to the conversation", "from the overview the origin is named for the view that was showing");
        await hub.CloseAppPageCommand.RunAsync();
        Check(hub.InstructionText == "A draft I have not sent" && hub.RecipientIndex == recipient, "Settings over a conversation returns to the same recipient and draft");

        // Read-only and replay.
        var viewer = CheckpointK.NewHub(b.W, Path.Combine(folder, "layouts-viewer"));
        await viewer.OpenAsync(b.Db, "Atlas");
        await viewer.OpenSettingsCommand.RunAsync();
        Check(viewer.SettingsVisible && viewer.CloseAppPageCommand.CanExecute(null) && viewer.OpenHelpCommand.CanExecute("about"), "a window that cannot write can still open Settings and Help");
        await viewer.CloseAppPageCommand.RunAsync();
        await hub.EnterReplayCommand.RunAsync();
        await hub.OpenHelpCommand.RunAsync("shortcuts");
        Check(hub.Replaying && hub.AppPageBackLabel == "Back to history replay", "Help opened during replay names the replay as its origin");
        await hub.CloseAppPageCommand.RunAsync();
        Check(hub.Replaying && closed.Last(), "Back returns to the replay without leaving it");
        await hub.LeaveReplayCommand.RunAsync();

        // No workspace.
        var welcome = new HubViewModel();
        await welcome.OpenSettingsCommand.RunAsync();
        Check(welcome.SettingsVisible && welcome.AppPageBackLabel == "Back to welcome", "at welcome Settings opens and Back names the welcome screen");
        await welcome.OpenHelpCommand.RunAsync("shortcuts");
        Check(welcome.HelpShortcutsVisible && welcome.ShortcutRows.Count > 20, "Help and its shortcut list work before any workspace is open");

        // View: each checkmark reads the state of its pane.
        await hub.OpenDeliverableAsync(hub.Deliverables[0].TaskId);
        await CheckpointJ.Until(() => hub.DashboardFocused && hub.SalesRows.Count == 2);
        Check(hub.ExplorerChecked == hub.ProjectsVisible && hub.AnalystChecked && !hub.DetailsChecked && !hub.TaskDetailsApply && !hub.ToggleInspectorCommand.CanExecute(null),
              "on a dashboard the analyst reads as showing and Task details is off and unavailable, not a command that would leave the dashboard");
        await hub.ToggleAnalystCommand.RunAsync();
        Check(!hub.AnalystChecked && !hub.AnalystOpen, "hiding the analyst clears its checkmark");
        await hub.ToggleAnalystCommand.RunAsync();
        await hub.ShowBoardCommand.RunAsync();
        Check(hub.TaskDetailsApply && hub.DetailsChecked == hub.InspectorVisible && hub.ToggleInspectorCommand.CanExecute(null), "on the board Task details is available and checked when the pane is showing");
        await hub.ToggleInspectorCommand.RunAsync();
        Check(hub.DetailsChecked == hub.InspectorVisible, "its checkmark follows the pane when it is hidden");
        await hub.ToggleProjectsCommand.RunAsync();
        Check(!hub.ExplorerChecked && hub.RailVisible, "collapsing the explorer clears its checkmark and leaves the rail");
        await hub.ShowOverviewCommand.RunAsync();
        Check(!hub.TaskDetailsApply && !hub.ToggleInspectorCommand.CanExecute(null), "Agent flow has no Task details pane, so the command is not offered there");

        // Reset keeps everything that is not layout.
        await hub.OpenDeliverableAsync(hub.Deliverables[0].TaskId);
        await CheckpointJ.Until(() => hub.DashboardFocused && hub.SalesRows.Count == 2);
        hub.SelectedSalesRow = hub.SalesRows.Single(r => r.Region == "Germany");
        hub.RevealSourceRow("B3");
        hub.SalesQuestion = "Draft kept through a reset";
        hub.FilterSearch = "ledger";
        await hub.WidenProjectsCommand.RunAsync();
        await hub.ToggleAnalystCommand.RunAsync();
        Check(hub.ProjectsWidth > 240 && !hub.AnalystOpen, "panel sizes and visibility can be changed away from the defaults");
        await hub.ResetPanelLayoutCommand.RunAsync();
        Check(hub.ProjectsWidth == 240 && hub.ProjectsVisible && hub.AnalystOpen && hub.AnalystWidth == 400, "Reset panel layout puts this workspace's panels back to their default sizes and visibility");
        Check(hub.DashboardFocused && hub.SelectedSourceRow?.Address == "B3" && hub.SalesQuestion == "Draft kept through a reset" && hub.FilterSearch == "ledger" && hub.DashboardState == state && EventCount(b.Db) == events,
              "a reset leaves the filter, revision, decision, source row and draft alone");
        var again = CheckpointK.NewHub(b.W, layouts);
        await again.OpenAsync(b.Db, "Atlas");
        Check(again.ProjectsWidth == 240 && again.ProjectsVisible && again.AnalystOpen, "the reset layout is what the next start restores");

        // Palette: the same labels as the menus, with a reason when something is not offered.
        hub.MenuQuery = "";
        var titles = hub.MenuEntries.Where(e => e.Kind == "action").Select(e => e.Title).ToHashSet();
        string[] wanted = ["Settings", "Getting started", "Keyboard shortcuts", "Diagnostics", "Send feedback", "About RoleCrew AI", "Explorer", "Task details", "Analyst panel", "Reset panel layout", "Latest dashboard"];
        Check(wanted.All(titles.Contains), "the command palette offers Settings, each Help destination and the View commands under the menu's own labels");
        await hub.ShowBoardCommand.RunAsync();
        var analyst = hub.MenuEntries.Single(e => e.Title == "Analyst panel");
        Check(!analyst.Enabled && analyst.DisabledReason == "Open a workbook dashboard first." && hub.MenuEntries.Single(e => e.Title == "Settings").Enabled, "a disabled palette entry gives its own reason, and Settings is always available");
        await hub.MenuEntries.Single(e => e.Title == "Keyboard shortcuts").Run();
        Check(hub.HelpShortcutsVisible && hub.AppPageBackLabel == "Back to the task board", "choosing a Help entry in the palette opens that topic and remembers the board");
        await hub.CloseAppPageCommand.RunAsync();
    }

    private static long EventCount(string db)
    {
        using var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={db};Mode=ReadOnly;Pooling=false");
        c.Open(); using var q = c.CreateCommand(); q.CommandText = "SELECT count(*) FROM events";
        return Convert.ToInt64(q.ExecuteScalar());
    }

    // --- The shortcut list is the gesture table ---------------------------------------------------------------------------------------
    private static void Shortcuts_()
    {
        foreach (bool mac in new[] { false, true })
        {
            var table = LocalMind.AgentHub.Shortcuts.For(mac);
            Check(table.Keys.All(HubViewModel.ShortcutLabels.ContainsKey), $"every {(mac ? "macOS" : "Windows")} gesture has a plain-language label in Help");
        }
        var win = LocalMind.AgentHub.Shortcuts.For(false); var macTable = LocalMind.AgentHub.Shortcuts.For(true);
        Check(win["Settings"].Key == Key.OemComma && win["Settings"].KeyModifiers == KeyModifiers.Control && macTable["Settings"].KeyModifiers == KeyModifiers.Meta, "Settings is Ctrl+, on Windows and Command+, on macOS");
        Check(win.Values.Concat(macTable.Values).Select(LocalMind.AgentHub.Shortcuts.Label).All(l => !l.Contains("Oem") && !System.Text.RegularExpressions.Regex.IsMatch(l, @"(^|\+)D\d$")) && LocalMind.AgentHub.Shortcuts.Label(win["Settings"]) == "Ctrl+," && LocalMind.AgentHub.Shortcuts.Label(win["ShowBoard"]) == "Ctrl+Shift+1",
              "shortcut labels read as people write them, Ctrl+, and Ctrl+Shift+1, never Oem or D codes");
        var hub = new HubViewModel();
        Check(hub.ShortcutRows.Count == win.Count && hub.ShortcutRows.Any(r => r.Action == "Settings" && r.Gesture == LocalMind.AgentHub.Shortcuts.Label(win["Settings"])), "Help lists exactly the gestures the window binds");
    }

    // --- The menus: no two siblings share an access key; Help, View and Go say what they open ------------------------------
    private static void MenuStructure()
    {
        string? xaml = null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null && xaml == null; dir = dir.Parent)
            if (Path.Combine(dir.FullName, "apps", "agent-hub", "MainWindow.axaml") is var f && File.Exists(f)) xaml = f;
        if (xaml == null) { Console.WriteLine("INFO the menu structure check needs the repository's MainWindow.axaml, which is not beside this build"); return; }
        XNamespace ns = "https://github.com/avaloniaui";
        var menu = XDocument.Load(xaml).Descendants(ns + "Menu").Single(m => (string?)m.Attribute("{http://schemas.microsoft.com/winfx/2006/xaml}Name") == "MainMenu");
        var clashes = new List<string>();
        void Walk(XElement parent, string path)
        {
            var items = parent.Elements(ns + "MenuItem").ToList();
            var keys = items.Select(i => ((string?)i.Attribute("Header") ?? "")).Select(h => h.IndexOf('_') is var at and >= 0 && at + 1 < h.Length ? char.ToLowerInvariant(h[at + 1]) : '\0').ToList();
            foreach (var g in keys.Where(k => k != '\0').GroupBy(k => k).Where(g => g.Count() > 1)) clashes.Add($"{path}: _{g.Key}");
            foreach (var i in items) Walk(i, path + " > " + ((string?)i.Attribute("Header") ?? ""));
        }
        Walk(menu, "Menu");
        Check(clashes.Count == 0, "no two sibling menu items share an access key" + (clashes.Count > 0 ? ": " + string.Join(", ", clashes) : ""));
        var view = menu.Elements(ns + "MenuItem").Single(m => (string?)m.Attribute("Header") == "_View");
        var toggles = view.Elements(ns + "MenuItem").Where(m => (string?)m.Attribute("ToggleType") == "CheckBox").Select(m => (string?)m.Attribute("Header")).ToList();
        Check(toggles.SequenceEqual(["_Explorer", "Task _details", "_Analyst panel"]), "View offers Explorer, Task details and Analyst panel as checkable items");
        var help = menu.Elements(ns + "MenuItem").Single(m => (string?)m.Attribute("Header") == "_Help").Descendants(ns + "MenuItem").Select(m => (string?)m.Attribute("CommandParameter")).Where(p => p != null).ToList();
        Check(new[] { "start", "shortcuts", "diagnostics", "feedback", "about" }.All(help.Contains), "Help has a direct route to Getting started, Keyboard shortcuts, Diagnostics, Feedback and About");
        Check(menu.Descendants(ns + "MenuItem").All(m => (string?)m.Attribute("Header") != "_Deliverables"), "Go no longer calls the latest-dashboard command Deliverables");
    }
}
