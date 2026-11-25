using System.Globalization;
using System.Text;

namespace LocalMind.AgentHub.Core;

public sealed partial class RunEngine
{
    private const string SalesPrompt = "The project owner is asking you about one figure. The figure and the rows below were computed by code from the owner's file "
        + "and are exact; do not recompute them differently and do not invent numbers. Answer using only these rows. For each cell you rely on, give its address with the worksheet "
        + "and its value exactly as listed. The workbook is the file; it is not a worksheet. If the question needs data that is not here, say so plainly.";
    internal const int MaxPacketRows = 200;

    /// <summary>
    /// Asks the role the owner chose about one region's total in one stored revision. The figure is re-read from the immutable source copy first;
    /// only a model on this computer is used. The reply is stored as model text next to the exact packet it was given.
    /// </summary>
    public CommandResult AskSalesFigure(string workspace, string commandId, string projectId, string outputId, string region, string question, string role)
    {
        question = question?.Trim() ?? "";
        if (question.Length is 0 or > 1000) throw Bad("invalid_text", "A question needs 1 to 1000 characters.", "Shorten it.");
        if (!Team.Roles.Contains(role)) throw Bad("unknown_role", $"“{role}” is not a role.", "Choose the planner, builder or reviewer.");
        if (TaskStore.CommandStatus(workspace, commandId) is { } done) return done;
        var view = SalesData.Open(workspace, outputId);
        if (view.ProjectId != projectId) throw Bad("not_found", "That revision is not in this project.", "Open the project the revision belongs to, then ask again.");
        if (view.Report is not { } report) throw Bad("sales_untraceable", view.Problem ?? "The figures of this revision cannot be traced.", "Import the file again to make a new revision, then ask about that.");
        var total = report.Totals.FirstOrDefault(t => t.Region == region) ?? throw Bad("not_found", $"Revision {view.Revision} has no region “{region}”.", "Choose one of the regions listed.");

        (string Provider, string Endpoint, bool IsCloud, string? CredentialRef, string Label) conn;
        string model, name;
        ProjectBrief guidance;
        ProjectSettings settings;
        using (var db = Reader.Open(workspace))
        {
            guidance = ProjectBrief.Read(db, projectId);
            name = guidance.DisplayRole(role);
            settings = Team.Settings(db, projectId);
            var a = Reader.Rows(db, "SELECT connection_id, model_id FROM assignments WHERE project_id=$p AND role=$r", ("$p", projectId), ("$r", role)).FirstOrDefault()
                ?? throw Bad("no_model", $"No model is assigned to the {name} for this project.", "Assign a local model to that role in Team, or ask another role.");
            conn = Team.Connection(db, Reader.S(a[0]));
            model = Reader.S(a[1]);
        }
        if (conn.IsCloud) throw Bad("sales_cloud", $"The {name} uses {model} on {conn.Label}, a cloud service. Questions about imported sales figures go only to a model on this computer, so nothing was sent.", "Assign a local model (Ollama) to a role in Team, or ask a role that already has one.");

        static string N(decimal d) => d.ToString(CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        var largest = total.LargestRow;
        sb.Append(SalesData.AnswerKey(outputId)).Append(region).Append('\n');
        sb.Append($"Revision {view.Revision}.\n");
        if (report.Format == "CSV") sb.Append($"File: {report.FileName} (CSV, no worksheets), SHA-256 {report.Sha256}\n");
        else sb.Append($"Workbook: {report.FileName} ({report.Format}), SHA-256 {report.Sha256}\nWorksheet: {report.Sheet}\n");
        sb.AppendLine($"Source columns: region = {report.RegionHeaderCell} ({report.RegionHeader}); revenue = {report.RevenueHeaderCell} ({report.RevenueHeader}).");
        sb.Append($"Figure: total Revenue for Region “{region}” = {N(total.Total)}, from {total.Rows.Count} row{(total.Rows.Count == 1 ? "" : "s")}. All regions together: {N(report.GrandTotal)}.\n");
        sb.Append($"The regional sum {N(total.Total)} is calculated, with no cell of its own. The largest single contribution is {SalesData.Where(report, largest.RevenueCell)} = {largest.RevenueText}.\n");
        sb.Append("Rows (Region cell, Revenue cell, value as written):\n");
        foreach (var r in total.Rows.Take(MaxPacketRows)) sb.Append($"Row {r.Row}: {r.RegionCell} = “{r.Region}”, {r.RevenueCell} = “{r.RevenueText}”\n");
        if (total.Rows.Count > MaxPacketRows) sb.Append($"[{total.Rows.Count - MaxPacketRows} more rows are not listed here; they are included in the total.]\n");
        foreach (var section in guidance.Sections(role)) sb.AppendLine($"\n{section.Heading}:\n{section.Body}");
        if (ChartInstructions.Requested(question))
            sb.AppendLine($"\n{ChartInstructions.Heading}:\n{ChartInstructions.Contract}");
        sb.Append("\nQuestion: ").Append(question);
        string packet = sb.ToString();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(settings.MaxSeconds));
        ChatResult res;
        try { res = Client(conn.Provider, conn.Endpoint, conn.CredentialRef).ChatAsync(new(model, [new("system", SalesPrompt), new("user", packet)], settings.MaxOutputTokens, false, null), _ => { }, cts.Token).GetAwaiter().GetResult(); }
        catch (ModelException e) { throw Bad(e.Code, $"{model} on {conn.Label} did not answer: {e.Message}", "Check that Ollama is running and the model is installed (Connections → Probe), then ask again."); }
        catch (OperationCanceledException) { throw Bad("timeout", $"{model} did not answer within {settings.MaxSeconds} seconds, so nothing was saved.", "Ask again, or raise the time limit in Team."); }
        string answer = res.Text.Trim();
        if (answer.Length == 0) throw Bad("empty_answer", $"{model} sent back an empty reply, so nothing was saved.", "Ask again, perhaps more specifically.");
        string askedOf = $"the {name} ({model} on {conn.Label}, this computer)";

        return TaskStore.Run(workspace, commandId, "sales_figure_asked", db =>
        {
            string id = newId();
            TaskStore.Exec(db, "INSERT INTO doc_answers(id,project_id,question,answer,status,model,destination,packet_text,created_at,invalid_refs) VALUES($i,$p,$q,$a,$s,$m,$d,$x,$at,NULL)",
                ("$i", id), ("$p", projectId), ("$q", question), ("$a", answer), ("$s", SalesData.AnswerStatus), ("$m", model), ("$d", askedOf), ("$x", packet), ("$at", Now));
            return new(id, view.Revision, view.TaskId, null, null, $"{role}|{region}");
        });
    }
}
