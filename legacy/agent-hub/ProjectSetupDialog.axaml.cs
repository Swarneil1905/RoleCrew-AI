using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LocalMind.AgentHub.Core;

namespace LocalMind.AgentHub;

public partial class ProjectSetupDialog : Window
{
    private readonly ProjectBrief original;
    private readonly Func<ProjectBrief, Task<string?>> submit;
    private readonly string[] notes;
    private readonly string[] titles;
    private int activeRole = -1;
    private bool saving;

    public ProjectSetupDialog() : this("", null, _ => Task.FromResult<string?>("Open a project to save changes.")) { }

    public ProjectSetupDialog(string project, TeamView? team, Func<ProjectBrief, Task<string?>> submit)
    {
        this.submit = submit;
        original = team?.Brief ?? new();
        titles = Team.Roles.Select(original.Title).ToArray();
        notes = Team.Roles.Select(original.Instructions).ToArray();
        InitializeComponent();
        DialogChrome.Apply(this, 600, () => RequestBox);
        ProjectName.Text = project;
        RequestBox.Text = original.Request;
        LeadBox.ItemsSource = Team.Roles.Select(role =>
        {
            var assignment = team?.Assignments.FirstOrDefault(a => a.Role == role);
            return $"{char.ToUpperInvariant(role[0])}{role[1..]} · {assignment?.ModelId ?? "no model assigned"}";
        }).ToArray();
        LeadBox.SelectedIndex = Array.IndexOf(Team.Roles, original.LeadRole);
        Roles.SelectedIndex = 0;
        ShowRole(0);
        Closing += (_, e) => { if (saving) e.Cancel = true; };
    }

    private void ChangeRole(object? sender, SelectionChangedEventArgs e)
    {
        if (RoleText != null && sender is TabControl { SelectedIndex: >= 0 } tabs) ShowRole(tabs.SelectedIndex);
    }

    private void ShowRole(int index)
    {
        if (activeRole == index) return;
        if (activeRole >= 0) StoreRole();
        activeRole = index;
        RoleText.Text = notes[index];
        RoleTitle.Text = titles[index];
    }

    private void StoreRole()
    {
        notes[activeRole] = RoleText.Text ?? "";
        titles[activeRole] = RoleTitle.Text ?? "";
    }

    private async void ImportInstructions(object? sender, RoutedEventArgs e)
    {
        int role = activeRole;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Insert role instructions",
            FileTypeFilter = [new FilePickerFileType("Markdown instructions") { Patterns = ["*.md"] }],
        });
        if (files.FirstOrDefault() is not { } file) return;
        try
        {
            await using var stream = await file.OpenReadAsync();
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true));
            char[] buffer = new char[ProjectBrief.RoleLimit + 1];
            int length = await reader.ReadBlockAsync(buffer.AsMemory());
            if (!IsVisible || saving) return;
            string previous = role == activeRole ? RoleText.Text ?? "" : notes[role];
            string combined = (previous.Length == 0 ? "" : previous + "\n\n") + new string(buffer, 0, length);
            if (combined.Length > ProjectBrief.RoleLimit) { Problem.Text = "Each role can have up to 8,000 characters. Shorten the file or the existing instructions."; return; }
            notes[role] = combined;
            if (role == activeRole) RoleText.Text = combined;
            Problem.Text = "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        { Problem.Text = "RoleCrew could not read that file. Choose a readable Markdown file."; }
    }

    private void Cancel(object? sender, RoutedEventArgs e) => Close(false);

    private async void Save(object? sender, RoutedEventArgs e)
    {
        if (saving || LeadBox.SelectedIndex < 0) return;
        StoreRole();
        var value = original with { Request = RequestBox.Text ?? "", LeadRole = Team.Roles[LeadBox.SelectedIndex],
            Planner = notes[0], Builder = notes[1], Reviewer = notes[2], PlannerTitle = titles[0], BuilderTitle = titles[1], ReviewerTitle = titles[2] };
        saving = true;
        IsEnabled = false;
        string? error;
        try { error = await submit(value); }
        finally { saving = false; IsEnabled = true; }
        if (error == null) Close(true);
        else Problem.Text = error;
    }
}
