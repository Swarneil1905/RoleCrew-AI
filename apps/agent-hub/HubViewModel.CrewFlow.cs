using LocalMind.AgentHub.Core;
using Microsoft.Data.Sqlite;

namespace LocalMind.AgentHub;

public sealed record CrewFlowRole(string Role, string Heading, string Model, string Provider, string Status,
    string Task, string Detail, bool IsLead, bool Active, bool Sent, string? TaskId);
public sealed record CrewFlowExchange(string Source, string Target, string TaskId, string Label,
    string TaskTitle, int Revision, string Recommendation)
{
    public string Result => Recommendation switch
    {
        "approve_recommended" => "Approval recommended",
        "changes_recommended" or "request_changes" => "Changes recommended",
        _ => "Review recorded",
    };
    private static string RoleName(string role, string fallback) => role switch
    {
        "planner" => "Planner", "builder" => "Builder", "reviewer" => "Reviewer", _ => fallback,
    };
    public string Participants => $"{RoleName(Source, "Author")} → {RoleName(Target, "Reviewer")}";
    public string Detail => $"Revision {Revision} · {Result} · {Participants}";
    public string AutomationName => "Open recorded handoff. " + Label;
}
public sealed record CrewFlowWork(string Role, string Model, string Provider, string Status, string TaskId, string Title, bool Sent, int Steps);
public sealed record CrewFlowSnapshot(IReadOnlyList<CrewFlowWork> Work, IReadOnlyList<CrewFlowExchange> Exchanges);

/// <summary>Small read-only projection: one current/latest attempt per role and twelve recorded reviews.
/// A review's author and output author are persisted identities, never guessed from role order.</summary>
public static class CrewFlowReader
{
    public static CrewFlowSnapshot Read(string file, string project)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        db.Open();
        using var transaction = db.BeginTransaction(deferred: true);
        List<CrewFlowWork> work = [];
        using (var cmd = db.CreateCommand())
        {
            cmd.Transaction = transaction;
            cmd.CommandText = """
                WITH ranked AS (
                  SELECT a.role,a.requested_model,a.provider,a.status,a.task_id,t.title,a.sent_at,a.steps,
                    ROW_NUMBER() OVER(PARTITION BY a.role ORDER BY CASE WHEN a.status IN ('leased','sending','streaming') THEN 0 ELSE 1 END, a.created_at DESC,a.id DESC) AS rank
                  FROM attempts a JOIN tasks t ON t.id=a.task_id WHERE a.project_id=$project)
                SELECT role,requested_model,provider,status,task_id,title,sent_at,steps FROM ranked WHERE rank=1 LIMIT 16
                """;
            cmd.Parameters.AddWithValue("$project", project);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) work.Add(new(reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),reader.GetString(5),!reader.IsDBNull(6),reader.GetInt32(7)));
        }
        List<CrewFlowExchange> exchanges = [];
        using (var cmd = db.CreateCommand())
        {
            cmd.Transaction = transaction;
            cmd.CommandText = """
                SELECT o.author_role,r.reviewer_role,t.id,t.title,o.revision,r.recommendation,author_run.role,review_run.role
                FROM reviews r JOIN outputs o ON o.id=r.output_id JOIN tasks t ON t.id=o.task_id
                LEFT JOIN runs author_run ON author_run.id=o.run_id AND author_run.task_id=o.task_id
                LEFT JOIN runs review_run ON review_run.id=r.run_id AND review_run.task_id=o.task_id
                WHERE t.project_id=$project ORDER BY r.created_at DESC,r.id DESC LIMIT 12
                """;
            cmd.Parameters.AddWithValue("$project", project);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) exchanges.Add(new(CanonicalRole(reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetString(0)),
                CanonicalRole(reader.IsDBNull(7) ? null : reader.GetString(7), reader.GetString(1)),reader.GetString(2),
                $"{reader.GetString(0)} → {reader.GetString(1)} · {reader.GetString(3)} · revision {reader.GetInt32(4)} reviewed · {reader.GetString(5).Replace('_', ' ')}",
                reader.GetString(3), reader.GetInt32(4), reader.GetString(5)));
        }
        transaction.Commit();
        return new(work, exchanges);
    }
    private static string CanonicalRole(string? runRole, string label)
    {
        if (runRole != null) return Team.Roles.Contains(runRole) ? runRole : "";
        // Historical records predate run IDs. Only the exact persisted role prefix is accepted.
        return Team.Roles.FirstOrDefault(role => label == role || label.StartsWith(role + " · ", StringComparison.Ordinal)) ?? "";
    }
}

public sealed partial class HubViewModel
{
    private CrewFlowSnapshot crewFlow = new([], []);
    private string? crewFlowFile, crewFlowProject;
    private long crewFlowGeneration;
    private bool crewFlowLoading;
    private bool crewFlowFailed;
    private IReadOnlyList<CrewFlowRole>? publishedCrewRoles;
    private IReadOnlyList<CrewFlowExchange>? publishedCrewExchanges;
    private string? publishedCrewScope;
    private bool CrewFlowCurrent => crewFlowFile == path && crewFlowProject == selected?.Id;
    public IReadOnlyList<CrewFlowExchange> CrewFlowExchanges => CrewFlowCurrent ? crewFlow.Exchanges : [];
    public bool IsCrewFlowRecipient(string role) => !RecipientNeedsReselect &&
        (EffectiveRecipientRoles.Contains("everyone") || EffectiveRecipientRoles.Contains(role));
    public string CrewFlowEmptyReviews => "No recorded reviews in this project.";
    public int CrewFlowDecisionCount => ProjectReviews.Count;
    public bool CrewFlowHasDecision => CrewFlowDecisionCount > 0;
    public string CrewFlowDecisionLabel => $"{CrewFlowDecisionCount} awaiting your decision";
    public Task OpenCrewFlowDecisionsAsync()
    {
        var pending = ProjectReviews;
        return pending.Count switch
        {
            0 => Task.CompletedTask,
            1 => OpenInboxItemCommand.RunAsync(pending[0]),
            _ => ShowInboxCommand.RunAsync()
        };
    }
    /// <summary>A role click adopts only that role's recorded task, and only before the owner chooses a task.
    /// Recipient dropdown changes retain their existing scope and do not call this method.</summary>
    public void SelectCrewFlowRecipient(string role)
    {
        if (!Team.Roles.Contains(role)) return;
        if (SelectedTask == null && CrewFlowCurrent && crewFlow.Work.FirstOrDefault(w => w.Role == role) is { } work
            && Tasks.FirstOrDefault(t => t.Id == work.TaskId) is { } task)
            SelectedTask = task;
        SelectCrewRecipient(role);
    }
    public void OpenCrewFlowTask(string? taskId)
    {
        if (Tasks.FirstOrDefault(t => t.Id == taskId) is not { } task) return;
        ShowBoardCommand.Execute(null);
        Select(task);
    }
    /// <summary>Notifies controls after synchronous assignment changes; refresh polling should also await RefreshCrewFlowAsync.</summary>
    public void RefreshCrewFlow()
    {
        // Keep ItemsControls, keyboard focus and accessibility identities stable during idle polls.
        var roles = CrewFlowRoles;
        var exchanges = CrewFlowExchanges;
        string scope = CrewFlowScope;
        if (publishedCrewRoles == null || !publishedCrewRoles.SequenceEqual(roles))
        { publishedCrewRoles = roles; Notify(nameof(CrewFlowRoles)); }
        if (publishedCrewScope != scope)
        { publishedCrewScope = scope; Notify(nameof(CrewFlowScope)); }
        if (publishedCrewExchanges == null || !publishedCrewExchanges.SequenceEqual(exchanges))
        { publishedCrewExchanges = exchanges; Notify(nameof(CrewFlowExchanges)); }
    }
    public async Task RefreshCrewFlowAsync()
    {
        string? file = path, project = selected?.Id;
        long generation = ++crewFlowGeneration;
        if (!IsWorkspace || file == null || project == null)
        { crewFlow = new([], []); crewFlowFile = null; crewFlowProject = null; crewFlowLoading = false; crewFlowFailed = false; RefreshCrewFlow(); return; }
        crewFlowLoading = true;
        if (!CrewFlowCurrent) crewFlowFailed = false;
        RefreshCrewFlow();
        CrewFlowSnapshot fresh;
        try { fresh = await Task.Run(() => CrewFlowReader.Read(file, project)); }
        catch (Exception e) when (IsDataError(e) || e is StoreException)
        {
            if (generation != crewFlowGeneration || path != file || selected?.Id != project) return;
            crewFlowFailed = true; crewFlowLoading = false; RefreshCrewFlow(); return;
        }
        if (generation != crewFlowGeneration || path != file || selected?.Id != project) return;
        crewFlow = fresh; crewFlowFile = file; crewFlowProject = project; crewFlowLoading = false; crewFlowFailed = false; RefreshCrewFlow();
    }
    public string CrewFlowScope => crewFlowFailed ? "Activity could not refresh. Use Refresh to retry."
        : !CrewFlowCurrent ? (crewFlowLoading ? "Loading project activity…" : "Project activity has not loaded yet")
        : $"Active roles  {crewFlow.Work.Count(w => IsFlowActive(w.Status))}   ·   Recorded reviews  {CrewFlowExchanges.Count}";
    private static bool IsFlowActive(string status) => status is "leased" or "sending" or "streaming";
    private static string FlowStatus(string status) => status switch
    {
        "leased" => "Starting", "sending" => "Waiting for model", "streaming" => "Answering", "completed" => "Finished",
        "failed" => "Failed", "needs_reconciliation" => "Needs your check", _ => status.Replace('_', ' ')
    };
    public IReadOnlyList<CrewFlowRole> CrewFlowRoles
    {
        get
        {
            var current = CurrentTeam;
            string lead = current?.Brief?.LeadRole ?? "planner";
            return Team.Roles.OrderBy(r => r == lead ? 0 : 1).Select(role =>
            {
                var assignment = current?.Assignments.FirstOrDefault(a => a.Role == role);
                var connection = current?.Connections.FirstOrDefault(c => c.Id == assignment?.ConnectionId);
                var attempt = CrewFlowCurrent ? crewFlow.Work.FirstOrDefault(w => w.Role == role) : null;
                string state = attempt != null ? FlowStatus(attempt.Status) : assignment == null ? "Unassigned" : !CrewFlowCurrent ? "Activity not loaded" : "Ready";
                string detail = attempt == null ? (!CrewFlowCurrent ? "Refresh project activity to see recorded work" : "No recorded attempt in this project") : $"Recorded attempt: {attempt.Model} · {attempt.Provider} · {attempt.Steps} {(attempt.Steps == 1 ? "step" : "steps")}";
                return new CrewFlowRole(role, RoleHeading(role), assignment?.ModelId ?? "Choose a model", connection?.Provider ?? "",
                    state, attempt?.Title ?? (!CrewFlowCurrent ? "Loading project activity" : "No recorded work in this project"), detail, role == lead,
                    attempt != null && IsFlowActive(attempt.Status), attempt?.Sent == true, attempt?.TaskId);
            }).ToArray();
        }
    }
}
