using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Styling;

namespace LocalMind.AgentHub;

public partial class MainWindow
{
    private const double CaptionButtonsWidth = 138;

    private void InitializeWindowChrome()
    {
        // Keep the platform titlebar on macOS/Linux. No fake move/resize loops or key interception.
        if (!OperatingSystem.IsWindows()) return;
        WindowDecorations = WindowDecorations.Full;
        WindowDecorationsTheme = (ControlTheme)this.FindResource("CrewWindowChrome")!;
        ExtendClientAreaToDecorationsHint = true;
        WindowDecorationProperties.SetElementRole(MenuChrome, WindowDecorationsElementRole.TitleBar);
        WindowDecorationProperties.SetElementRole(MainMenu, WindowDecorationsElementRole.User);
        WindowDecorationProperties.SetElementRole(ChromeFindCommand, WindowDecorationsElementRole.User);
        UpdateChromeMetrics(Appearance.CurrentScale);
        Appearance.ScaleChanged += UpdateChromeMetrics;
        Closed += (_, _) => Appearance.ScaleChanged -= UpdateChromeMetrics;
        MenuChrome.SizeChanged += (_, _) => UpdateChromeMetrics(Appearance.CurrentScale);
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty) UpdateChromeMetrics(Appearance.CurrentScale);
        };
        Opened += (_, _) =>
        {
            // Composition can be unavailable in a Windows remote session; retain the native frame then.
            if (IsExtendedIntoWindowDecorations) return;
            ExtendClientAreaToDecorationsHint = false;
            WindowDecorationsTheme = null;
            MenuChrome.ColumnDefinitions[4].Width = new GridLength(0);
            WindowDecorationProperties.SetElementRole(MenuChrome, WindowDecorationsElementRole.None);
        };
    }

    private void UpdateChromeMetrics(double scale)
    {
        if (!ExtendClientAreaToDecorationsHint) return;
        scale = Math.Clamp(scale, .5, 3);
        // App zoom affects the content, whereas caption controls are platform-DIP sized.
        MenuChrome.ColumnDefinitions[4].Width = new GridLength(WindowState == WindowState.FullScreen ? 0 : CaptionButtonsWidth / scale);
        ExtendClientAreaTitleBarHeightHint = 32 * scale;
        bool compact = MenuChrome.Bounds.Width > 0 && MenuChrome.Bounds.Width < 900;
        ChromeCommandLabel.IsVisible = !compact;
    }
}
