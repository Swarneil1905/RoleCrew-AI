using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace LocalMind.AgentHub;

/// <summary>What every window the app owns shares: the app's text size, a height that fits the screen, an initial focus, and a return to the control that opened it.</summary>
internal static class DialogChrome
{
    /// <summary>Call once after InitializeComponent. <paramref name="baseWidth"/> is the width at 100% text size; <paramref name="firstFocus"/> names the control that takes focus when the window opens.</summary>
    public static void Apply(Window w, double baseWidth, Func<Control?>? firstFocus = null)
    {
        var body = w.Content as Control;
        var host = new LayoutTransformControl();
        w.Content = host; // replacing the content releases the old child, which can then have a new parent
        host.Child = body;
        void Scale(double s)
        {
            host.LayoutTransform = new ScaleTransform(s, s);
            w.Width = baseWidth * s;
        }
        Scale(Appearance.CurrentScale);
        Appearance.ScaleChanged += Scale;
        Control? origin = null;
        w.Opened += (_, _) =>
        {
            // Never taller than the window that opened it; the body scrolls and the buttons stay in view.
            if (w.Owner is Window owner) { origin = owner.FocusManager?.GetFocusedElement() as Control; w.MaxHeight = Math.Max(240, owner.Bounds.Height - 24); w.MaxWidth = Math.Max(baseWidth, owner.Bounds.Width - 24); }
            Dispatcher.UIThread.Post(() => firstFocus?.Invoke()?.Focus(), DispatcherPriority.Loaded);
        };
        w.Closed += (_, _) =>
        {
            Appearance.ScaleChanged -= Scale;
            // Background priority runs after a caller's own focus restore, so the control that opened the dialog wins.
            if (origin is { IsEffectivelyVisible: true, IsEnabled: true } back) Dispatcher.UIThread.Post(() => { if (back.IsAttachedToVisualTree()) back.Focus(); }, DispatcherPriority.Background);
        };
    }
}
