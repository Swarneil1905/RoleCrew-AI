using System.Drawing;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Microsoft.Web.WebView2.Core;

namespace LocalMind.AgentHub;

/// <summary>Only the embedded renderer executes. Model output and workbook values arrive as JSON messages.</summary>
public sealed class ChartStudioWindow : Window
{
    private static readonly Lazy<string> Document = new(() =>
    {
        using var stream = typeof(ChartStudioWindow).Assembly.GetManifestResourceStream("RoleCrew.ChartStudio.html")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private CoreWebView2Controller? controller;
    private bool closed;

    public ChartStudioWindow(ChartArtifact artifact)
    {
        Title = $"{artifact.Title} · RoleCrew Chart Studio";
        Width = 1050; Height = 740; MinWidth = 440; MinHeight = 280;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = new TextBlock { Text = "Opening chart…", Margin = new Thickness(22) };
        Opened += async (_, _) =>
        {
            if (!OperatingSystem.IsWindows()) { ShowData(artifact, "Chart values"); return; }
            try
            {
                var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                if (hwnd == IntPtr.Zero) throw new InvalidOperationException("The window handle is unavailable.");
                var profile = Path.Combine(LaunchOptions.DataRoot, "chart-studio-runtime");
                var env = await CoreWebView2Environment.CreateAsync(null, profile);
                if (closed) return;
                var child = await env.CreateCoreWebView2ControllerAsync(hwnd);
                if (closed) { child.Close(); return; }
                controller = child;
                var view = child.CoreWebView2;
                view.Settings.AreHostObjectsAllowed = false;
                void Match(double _) { if (closed || controller == null) return; view.Profile.PreferredColorScheme = Appearance.CurrentName == "Light" ? CoreWebView2PreferredColorScheme.Light : CoreWebView2PreferredColorScheme.Dark; controller.ZoomFactor = Appearance.CurrentScale; }
                Match(0); Appearance.ScaleChanged += Match; Closed += (_, _) => Appearance.ScaleChanged -= Match; // the renderer follows the app's theme and text size, not only Windows'

                view.Settings.AreDefaultContextMenusEnabled = false;
                view.Settings.AreDevToolsEnabled = false;
                view.Settings.IsStatusBarEnabled = false;
                view.NewWindowRequested += (_, e) => e.Handled = true;
                bool initialNavigation = true;
                view.NavigationStarting += (_, e) =>
                {
                    e.Cancel = !initialNavigation || !(e.Uri == "about:blank" || e.Uri.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase));
                    initialNavigation = false;
                };
                view.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
                view.WebMessageReceived += (_, e) =>
                {
                    if (closed || e.WebMessageAsJson != "\"ready\"") return;
                    view.PostWebMessageAsJson(JsonSerializer.Serialize(artifact, Json));
                    Content = null;
                };
                view.ProcessFailed += (_, _) => { if (!closed) ShowData(artifact, "The chart renderer stopped. Its values are available below."); };
                RefreshBounds();
                child.IsVisible = true;
                view.NavigateToString(Document.Value);
            }
            catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or System.Runtime.InteropServices.COMException
                or DllNotFoundException or InvalidOperationException or UnauthorizedAccessException or IOException)
            { if (!closed) ShowData(artifact, "Interactive rendering is unavailable. The chart values are listed below."); }
        };
        SizeChanged += (_, _) => RefreshBounds();
        ScalingChanged += (_, _) => RefreshBounds();
        Closed += (_, _) => { closed = true; controller?.Close(); controller = null; };
    }

    private void RefreshBounds()
    {
        if (controller != null)
            controller.Bounds = new Rectangle(0, 0, (int)Math.Round(ClientSize.Width * RenderScaling), (int)Math.Round(ClientSize.Height * RenderScaling));
    }

    private void ShowData(ChartArtifact artifact, string caption)
    {
        controller?.Close(); controller = null;
        var panel = new DockPanel { Margin = new Thickness(18), LastChildFill = true };
        var heading = new StackPanel { Spacing = 4, Margin = new Thickness(0,0,0,12) };
        heading.Children.Add(new TextBlock { Text = artifact.Title, FontSize = 22, FontWeight = FontWeight.SemiBold });
        heading.Children.Add(new TextBlock { Text = artifact.Context });
        heading.Children.Add(new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap });
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(heading);
        panel.Children.Add(new ListBox { ItemsSource = artifact.Points.Select(p => $"{p.Label}    {p.Exact} {artifact.Unit}").ToArray() });
        var host = new LayoutTransformControl { Child = panel };
        void Scale(double s) => host.LayoutTransform = new ScaleTransform(s, s);
        Scale(Appearance.CurrentScale); Appearance.ScaleChanged += Scale; Closed += (_, _) => Appearance.ScaleChanged -= Scale;
        Content = host;
    }
}
