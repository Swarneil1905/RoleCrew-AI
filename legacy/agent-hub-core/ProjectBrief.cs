using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMind.AgentHub.Core;

public sealed record ProjectBrief(string Request = "", string LeadRole = "planner", string Planner = "",
                                  string Builder = "", string Reviewer = "", int Revision = 0,
                                  string PlannerTitle = "", string BuilderTitle = "", string ReviewerTitle = "")
{
    public const int RequestLimit = 4000;
    public const int RoleLimit = 8000;
    internal const string BriefHeading = "Project brief";
    internal const string RoleHeading = "Instructions for the ";

    public string Instructions(string role) => role switch
    {
        "planner" => Planner,
        "builder" => Builder,
        "reviewer" => Reviewer,
        _ => "",
    };

    public string Title(string role) => role switch { "planner" => PlannerTitle, "builder" => BuilderTitle, "reviewer" => ReviewerTitle, _ => "" };
    public string DisplayRole(string role) => Title(role) is { Length: > 0 } name ? $"{name} ({role})" : role;

    internal IEnumerable<PacketSection> Sections(string role)
    {
        if (Request.Length > 0) yield return new(BriefHeading, Request, 0, null, null, false);
        string text = Instructions(role);
        if (Title(role) is { Length: > 0 } name) text = $"Project role: {name}\n{text}".TrimEnd();
        if (text.Length > 0) yield return new(RoleHeading + role, text, 0, null, null, false, $"{role}-instructions.md");
    }

    internal static ProjectBrief Read(SqliteConnection db, string project)
    {
        // A read-only window may be inspecting an older workspace before a writer upgrades it.
        if (TaskStore.Scalar<long>(db, "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='project_briefs'") == 0) return new();
        var json = TaskStore.Scalar<string>(db, "SELECT settings FROM project_briefs WHERE project_id=$p", ("$p", project));
        return json == null ? new() : JsonSerializer.Deserialize<ProjectBrief>(json, Protocol.Json) ?? new();
    }

    public static CommandResult Save(string ws, string commandId, string project, ProjectBrief value) =>
        TaskStore.Run(ws, commandId, "project_brief_changed", db =>
        {
            if (TaskStore.Scalar<long>(db, "SELECT count(*) FROM projects WHERE id=$p", ("$p", project)) == 0)
                throw new StoreException("not_found", "This project no longer exists.", "Open another project.");
            if (!Team.Roles.Contains(value.LeadRole) || value.Request == null || value.Request.Length > RequestLimit ||
                Team.Roles.Any(r => value.Instructions(r) is not { Length: <= RoleLimit } || value.Title(r) is not { Length: <= 60 } || value.Title(r).Any(char.IsControl)))
                throw new StoreException("invalid_brief", "Choose a lead role and keep the brief and role instructions within their limits.", "Shorten the text before saving.");
            if (Read(db, project).Revision != value.Revision)
                throw new StoreException("stale_brief", "Another window saved a newer project brief.", "Reopen project setup to read the latest version.");
            var saved = value with { Request = value.Request.Trim(), Planner = value.Planner.Trim(), Builder = value.Builder.Trim(),
                Reviewer = value.Reviewer.Trim(), PlannerTitle = value.PlannerTitle.Trim(), BuilderTitle = value.BuilderTitle.Trim(),
                ReviewerTitle = value.ReviewerTitle.Trim(), Revision = value.Revision + 1 };
            TaskStore.Exec(db, "INSERT INTO project_briefs(project_id,settings) VALUES($p,$s) ON CONFLICT(project_id) DO UPDATE SET settings=excluded.settings",
                ("$p", project), ("$s", JsonSerializer.Serialize(saved, Protocol.Json)));
            return new(project, saved.Revision, "", null, null, "Saved the project brief and role instructions.");
        });
}
