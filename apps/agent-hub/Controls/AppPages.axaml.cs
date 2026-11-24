using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace LocalMind.AgentHub.Controls;

public partial class AppPages : UserControl
{
    private HubViewModel? hub;

    public AppPages()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => hub = DataContext as HubViewModel;
        // From the search box, Down or Enter goes straight to the first setting that is still showing.
        SettingsSearch.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Down or Key.Enter)) return;
            FocusFirstSetting();
            e.Handled = true;
        };
        // Escape: clear a search first, then go back. A drop-down that is open takes Escape itself, so it never reaches here.
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || e.Handled) return;
            if (hub?.SettingsVisible == true && SettingsSearch.IsFocused && SettingsSearch.Text?.Length > 0) hub.SettingsQuery = "";
            else hub?.CloseAppPageCommand.Execute(null);
            e.Handled = true;
        };
    }

    /// <summary>Settings opens on its search box. Help opens on the topic that is showing.</summary>
    public void FocusStart()
    {
        if (hub?.SettingsVisible == true) SettingsSearch.Focus();
        else (HelpTopics.Children.OfType<Button>().FirstOrDefault(b => b.Classes.Contains("active")) ?? BackButton).Focus();
    }

    private void FocusFirstSetting()
    {
        Control? first = ThemeBox.IsEffectivelyVisible ? ThemeBox : SizeBox.IsEffectivelyVisible ? SizeBox : ShowAllSettings.IsEffectivelyVisible ? ShowAllSettings : ResetSettings;
        Dispatcher.UIThread.Post(() => first.Focus(), DispatcherPriority.Input);
    }
}
