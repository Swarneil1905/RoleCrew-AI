using System.Collections.ObjectModel;
using System.ComponentModel;
using LocalMind.AgentHub.Core;

namespace LocalMind.AgentHub;

public sealed class CrewRecipientRow(string role, HubViewModel hub) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Role => role;
    public string Label => hub.CrewRoleLabel(role);
    public bool Selected
    {
        get => hub.EffectiveRecipientRoles.Contains("everyone") || hub.EffectiveRecipientRoles.Contains(role);
        set
        {
            if (Selected == value) return;
            hub.SelectCrewRecipients(Team.Roles.Where(r => r == role ? value : hub.EffectiveRecipientRoles.Contains("everyone") || hub.EffectiveRecipientRoles.Contains(r)));
        }
    }
    internal void Refresh() { PropertyChanged?.Invoke(this, new(nameof(Label))); PropertyChanged?.Invoke(this, new(nameof(Selected))); }
}

/// <summary>The inspector shares the channel's worker, previews, draft and policy checks.</summary>
public sealed partial class HubViewModel
{
    private string[]? crewRecipientSubset;
    internal string[] EffectiveRecipientRoles => crewRecipientSubset ?? RecipientSets[Math.Clamp(RecipientIndex, 0, RecipientSets.Length - 1)];
    public ObservableCollection<CrewRecipientRow> CrewRecipients { get; } = [];
    public ObservableCollection<ChannelRow> CrewMessages { get; } = [];
    private bool crewInitialized;
    private int crewInspectorTabIndex;
    public int CrewInspectorTabIndex
    {
        get => crewInspectorTabIndex;
        set { if (value is < 0 or > 2 || value == crewInspectorTabIndex) return; crewInspectorTabIndex = value; Notify(); }
    }
    private readonly object crewFeedGate = new();
    private int composerGeneration, composerEditGeneration;
    private bool crewWholeTask = true;
    public int CrewConversationScopeIndex
    {
        get => crewWholeTask ? 1 : 0;
        set
        {
            if (value is not (0 or 1) || crewWholeTask == (value == 1)) return;
            crewWholeTask = value == 1;
            RefreshCrewConversationView();
        }
    }
    public string CrewConversationScopeNote => crewWholeTask ? "All recorded roles and shared activity in this task scope."
        : "Only the selected roles and instructions addressed to them. Older unattributed activity is in Whole task.";
    public IReadOnlyList<AttemptRow> CrewAttempts => AttemptRows.Where(a => a.A.ProjectId == selected?.Id &&
        (selectedTask == null || a.A.TaskId == selectedTask.Id) && (crewWholeTask || CrewChosenRoles.Contains(a.A.Role))).ToArray();
    public bool CrewMessagesEmpty => CrewMessages.Count == 0;
    public string CrewPackets => string.Join("\n\n", lastPreviews.Select(p => $"{p.Role} · {p.Model} · {p.ConnectionLabel}\n{p.PacketText}"));
    public WorkspaceCommand CrewConsentCommand { get; private set; } = null!;
    public event Action? CrewExchangeOpened;
    internal string CrewScopeKey => $"{path}|{selected?.Id}|{selectedTask?.Id}";
    private string[] CrewChosenRoles => EffectiveRecipientRoles.Contains("everyone") ? Team.Roles : EffectiveRecipientRoles;
    public string CrewTitle => crewWholeTask ? (HasTask ? "Task channel" : "Project channel") : CrewChosenRoles.Length == 1 ? RoleHeading(CrewChosenRoles[0]) : "Selected roles";
    public string CrewProvider => !crewWholeTask && CrewChosenRoles.Length == 1 ? CrewFlowRoles.FirstOrDefault(r => r.Role == CrewChosenRoles[0])?.Provider ?? "" : "";
    public bool CrewHasProvider => CrewProvider.Length > 0;
    public string CrewRecipientSummary => EffectiveRecipientRoles.Contains("everyone") ? "Everyone" : CrewChosenRoles.Length == 0 ? "Choose recipients" : string.Join(" + ", CrewChosenRoles.Select(RoleHeading));
    public string CrewIdentity => crewWholeTask ? selectedTask?.Title ?? ProjectHeading : CrewChosenRoles.Length == 1 ? CrewRoleLabel(CrewChosenRoles[0]).Split(" · ").Last() : $"{CrewChosenRoles.Length} roles selected · you are in the loop";
    public string CrewActivity => string.Join(" · ", CrewFlowRoles.Where(r => (crewWholeTask || CrewChosenRoles.Contains(r.Role)) && r.Active).Select(r => $"{r.Heading}: {r.Status}"));
    public bool CrewIsActive => CrewActivity.Length > 0;
    public string CrewTaskLabel => selectedTask is { } t ? $"About: {t.Title}" : "Choose a task";
    public bool CrewNeedsTask => selectedTask == null;
    public bool CrewHasNote => ComposerNote.Length > 0;
    public string CrewScope => SelectedTask is { } t ? $"Conversation · {t.Title}" : "Project conversation · choose a task below before sending";
    public string CrewContext => HasTask ? $"{ProjectHeading}\n{InstructionNote}\n{ProjectRequest}" : $"{ProjectHeading}\n{ProjectRequest}\nSelect the task this message should guide. Each recipient receives its own task handoff packet.";
    internal string CrewRoleLabel(string role)
    {
        var a = CurrentTeam?.Assignments.FirstOrDefault(x => x.Role == role);
        return $"{RoleHeading(role)} · {a?.ModelId ?? "no model assigned"}";
    }

    public void InitializeCrewChat()
    {
        if (crewInitialized) return;
        crewInitialized = true;
        CrewConsentCommand = new(_ => CanWrite && lastPreviews.Any(p => p.ConsentStatus is "required" or "files_not_covered"), async _ =>
        {
            string ws = path!;
            int generation = composerGeneration;
            var previews = lastPreviews.Where(p => p.ConsentStatus is "required" or "files_not_covered").ToArray();
            await Guarded(async () =>
            {
                var worker = await Worker();
                foreach (var p in previews)
                    await worker.GrantConsentAsync(ws, Guid.NewGuid().ToString("N"), p.ProjectId, p.ConnectionId!, p.Model!, p.FileNames.ToArray());
                if (path == ws && composerGeneration == generation) await PreviewInstructionCommand.RunAsync();
            });
        });
        commands = [.. commands, CrewConsentCommand];
        foreach (var role in Team.Roles) CrewRecipients.Add(new(role, this));
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SelectedTask) or nameof(SelectedProject))
            {
                InvalidateCrewPreview();
                RefreshCrewFeed();
            }
            if (e.PropertyName is nameof(SelectedTask) or nameof(SelectedProject) or nameof(ProjectRequest) or nameof(ComposerRecipient) or nameof(CrewFlowRoles))
            {
                foreach (var row in CrewRecipients) row.Refresh();
                Notify(nameof(CrewScope)); Notify(nameof(CrewContext));
                foreach (var name in new[] { nameof(CrewTitle), nameof(CrewProvider), nameof(CrewHasProvider), nameof(CrewRecipientSummary), nameof(CrewIdentity), nameof(CrewActivity), nameof(CrewIsActive), nameof(CrewTaskLabel), nameof(CrewNeedsTask) }) Notify(name);
            }
            if (e.PropertyName == nameof(ComposerNote)) Notify(nameof(CrewHasNote));
            if (e.PropertyName == nameof(ComposerRecipient)) RefreshCrewFeed();
            if (e.PropertyName == nameof(InstructionPreview)) { Notify(nameof(CrewPackets)); CrewConsentCommand.Changed(); ConfirmImagesCommand.Changed(); }
        };
        channelRows.CollectionChanged += (_, _) => RefreshCrewFeed();
        AttemptRows.CollectionChanged += (_, _) => Notify(nameof(CrewAttempts));
        RefreshCrewFeed();
    }

    public void SelectCrewRecipient(string role)
    {
        InitializeCrewChat();
        SelectCrewRecipients(role == "everyone" ? Team.Roles : [role]);
    }

    public void SelectCrewRecipients(IEnumerable<string> roles)
    {
        var chosen = Team.Roles.Where(roles.ToHashSet(StringComparer.Ordinal).Contains).ToArray();
        crewRecipientSubset = chosen.Length == Team.Roles.Length ? ["everyone"] : chosen;
        crewWholeTask = chosen.Length == Team.Roles.Length;
        recipientIndex = chosen.Length == Team.Roles.Length ? 3 : chosen.Length == 1 ? Array.FindIndex(RecipientSets, x => x[0] == chosen[0]) : -1;
        RecipientNeedsReselect = chosen.Length == 0;
        ComposerNote = chosen.Length == 0 ? "Choose at least one recipient." : "";
        InvalidateCrewPreview();
        Notify(nameof(RecipientIndex));
        ComposerChanged();
        foreach (var row in CrewRecipients) row.Refresh();
        RefreshCrewConversationView();
    }

    private void RefreshCrewConversationView()
    {
        RefreshCrewFeed();
        foreach (var name in new[] { nameof(CrewConversationScopeIndex), nameof(CrewConversationScopeNote), nameof(CrewTitle), nameof(CrewProvider), nameof(CrewHasProvider), nameof(CrewIdentity), nameof(CrewActivity), nameof(CrewIsActive), nameof(CrewAttempts) }) Notify(name);
    }

    private void InvalidateCrewPreview()
    {
        composerGeneration++;
        instructionBindings = null; lastPreviews = []; InstructionPreview = "";
        Notify(nameof(InstructionPreview)); Notify(nameof(HasInstructionPreview));
    }

    private void RefreshCrewFeed()
    {
        lock (crewFeedGate)
        {
            var source = allRows;
            string? project = selected?.Id, task = selectedTask?.Id;
            bool whole = crewWholeTask;
            var roles = CrewChosenRoles;
            var rows = source.Where(r => r.Message.ProjectId == project && (task == null || r.Message.TaskId == task) &&
                (whole || r.Message.SourceRole is { } role && roles.Contains(role) || r.Message.RecipientRoles?.Any(roles.Contains) == true)).TakeLast(100).ToArray();
            if (!CrewMessages.SequenceEqual(rows))
            {
                CrewMessages.Clear();
                foreach (var row in rows) CrewMessages.Add(row);
            }
            Notify(nameof(CrewMessagesEmpty));
            Notify(nameof(CrewAttempts));
        }
    }

    /// <summary>Opens the real task exchange without inventing reply relationships absent from stored events.</summary>
    public void OpenCrewExchange(string taskId)
    {
        if (Tasks.FirstOrDefault(t => t.Id == taskId) is not { } task) return;
        InitializeCrewChat();
        SelectedTask = task;
        crewWholeTask = true;
        RefreshCrewConversationView();
        if (!OverviewVisible) OpenCrewConversation(); else RevealCrewConversation();
        CrewExchangeOpened?.Invoke();
    }
}
