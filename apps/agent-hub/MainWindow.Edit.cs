using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace LocalMind.AgentHub;

public partial class MainWindow
{
    private Control? editTarget;

    private void ConfigureEditMenu()
    {
        var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        // Text controls handle these gestures themselves. Window-wide bindings would also catch password fields and dialogs.
        UndoItem.InputGesture = new(Key.Z, primary);
        RedoItem.InputGesture = OperatingSystem.IsMacOS() ? new(Key.Z, primary | KeyModifiers.Shift) : new(Key.Y, primary);
        CutItem.InputGesture = new(Key.X, primary);
        CopyItem.InputGesture = new(Key.C, primary);
        PasteItem.InputGesture = new(Key.V, primary);
        SelectAllItem.InputGesture = new(Key.A, primary);
        FindTaskItem.InputGesture = new(Key.F, primary);
        KeyBindings.Add(new KeyBinding { Gesture = FindTaskItem.InputGesture, Command = new WorkspaceCommand(
            _ => !hub.MenuOpen && !hub.AppPageVisible && !hub.WelcomeVisible, _ => { FocusTaskSearch(); return Task.CompletedTask; }) });
        EditMenu.SubmenuOpened += (_, _) =>
        {
            editTarget = lastFocus is { IsEffectivelyVisible: true, IsEnabled: true } ? lastFocus : null;
            var box = editTarget as TextBox;
            var selection = editTarget as SelectableTextBlock;
            UndoItem.IsEnabled = box is { IsReadOnly: false, CanUndo: true };
            RedoItem.IsEnabled = box is { IsReadOnly: false, CanRedo: true };
            CutItem.IsEnabled = box is { IsReadOnly: false, CanCut: true };
            CopyItem.IsEnabled = box?.CanCopy == true || selection?.CanCopy == true;
            PasteItem.IsEnabled = box is { IsReadOnly: false, CanPaste: true };
            SelectAllItem.IsEnabled = !string.IsNullOrEmpty(box?.Text ?? selection?.Text);
            FindTaskItem.IsEnabled = !hub.WelcomeVisible;
        };
    }

    private void EditText(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string action } || editTarget is not { IsEffectivelyVisible: true, IsEnabled: true } target) return;
        if (target is TextBox box)
        {
            switch (action)
            {
                case "Undo" when !box.IsReadOnly: box.Undo(); break;
                case "Redo" when !box.IsReadOnly: box.Redo(); break;
                case "Cut" when !box.IsReadOnly: box.Cut(); break;
                case "Copy": box.Copy(); break;
                case "Paste" when !box.IsReadOnly: box.Paste(); break;
                case "SelectAll": box.SelectAll(); break;
            }
        }
        else if (target is SelectableTextBlock text)
        {
            if (action == "Copy") text.Copy();
            if (action == "SelectAll") text.SelectAll();
        }
    }

    private void FindTask(object? sender, RoutedEventArgs e) => FocusTaskSearch();

    private void FocusTaskSearch()
    {
        hub.ShowBoardCommand.Execute(null);
        Dispatcher.UIThread.Post(() => { TaskSearch.Focus(); TaskSearch.SelectAll(); }, DispatcherPriority.Background);
    }
}
