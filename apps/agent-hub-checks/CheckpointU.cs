using System.IO.Compression;
using System.Text;
using LocalMind.AgentHub.Core;
using LocalMind.AgentHub;

internal static class CheckpointU
{
    private static string Id() => Guid.NewGuid().ToString("N");

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Console.WriteLine($"PASS {message}");
    }

    private static byte[] Workbook(bool formula)
    {
        string value = formula ? "<f>1-3</f><v>-2</v>" : "<v>-2</v>";
        return Book("Returns", $"""
            <row r="1"><c r="B1" t="inlineStr"><is><t>Revenue</t></is></c><c r="D1" t="inlineStr"><is><t>Region</t></is></c></row>
            <row r="7"><c r="B7">{value}</c><c r="D7" t="inlineStr"><is><t>UK</t></is></c></row>
            """);
    }

    private static byte[] Book(string sheet, string rows)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
        {
            void Part(string name, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(xml);
            }
            Part("xl/workbook.xml", $"""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="{sheet}" r:id="r1"/></sheets></workbook>""");
            Part("xl/_rels/workbook.xml.rels", """<Relationships><Relationship Id="r1" Target="worksheets/sheet1.xml"/></Relationships>""");
            Part("xl/worksheets/sheet1.xml", $"""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>{rows}</sheetData></worksheet>""");
        }
        return bytes.ToArray();
    }

    private static string Text(string cell, string text) => $"""<c r="{cell}" t="inlineStr"><is><t>{text}</t></is></c>""";

    /// <summary>Reply checks against a workbook shaped like the recorded Germany case: Sheet1, revenue in column J, J126 = 1017338.</summary>
    private static void ReplyChecks()
    {
        var sample = SalesData.Analyze("financial-sample.xlsx", Book("Sheet1", $"""
            <row r="1">{Text("B1", "Region")}{Text("J1", "Revenue")}</row>
            <row r="2">{Text("B2", "Germany")}<c r="J2"><v>488002.8199999999915</v></c></row>
            <row r="3">{Text("B3", "France")}<c r="J3"><v>700</v></c></row>
            <row r="126">{Text("B126", "Germany")}<c r="J126"><v>1017338</v></c></row>
            """));
        Check(sample.Totals.Single(t => t.Region == "Germany").Total == 1505340.8199999999915m, "the Germany fixture keeps its 19-digit decimal subtotal");

        const string recorded = "The largest single contribution ... comes from cell **J126**, which contains the value **1017338**.\n"
            + "* **Worksheet:** financial-sample.xlsx\n* **Cell Address:** J126\n* **Value:** 1017338.8199999999915";
        var wrong = SalesData.CheckReply(sample, "Germany", recorded);
        Check(wrong.Cells.Count == 2 && wrong.Cells[0].State == SalesCheck.Matches
              && wrong.Cells[1] is { State: SalesCheck.Differs } d && d.Note.Contains("1017338.8199999999915") && d.Note.Contains("Sheet1!J126 = 1017338 ")
              && wrong.Summary.StartsWith("1 value in the reply differs") && wrong.Summary.Contains("The rest of the reply was not checked"),
            "the recorded Germany reply is flagged: its stated 1017338.8199999999915 differs from Sheet1!J126 = 1017338");

        var mixed = SalesData.CheckReply(sample, "Germany",
            "See Sheet2!J126 = 5, cell Z9 = 3 and FY2024 = 9. '[financial-sample.xlsx]Sheet1'!$J$126 is 1,017,338.00 and J3 = $1,017,339.");
        Check(mixed.Cells.Select(c => c.State).SequenceEqual([SalesCheck.NotChecked, SalesCheck.NotChecked, SalesCheck.Matches, SalesCheck.Differs])
              && mixed.Cells[0].Note.Contains("Sheet2") && mixed.Cells[3].Note.Contains("not part of the Germany total"),
            "foreign sheets and unread cells are marked not checked, FY2024 is ignored, a qualified grouped value matches and a wrong amount differs");

        var none = SalesData.CheckReply(sample, "Germany", "Germany sold the most in the second half.");
        Check(none.Cells.Count == 0 && none.Summary.Contains("none of it was checked"), "a reply without cell references says nothing in it was checked");
        var joined = SalesData.CheckReply(sample, "Germany", "J2 and J126 = 1505340.8199999999915 together.");
        Check(joined.Cells.All(c => c.State == SalesCheck.Found), "a sum stated after two joined cells is not read as either cell's value");
        var flood = SalesData.CheckReply(sample, "Germany", string.Concat(Enumerable.Repeat("J3 = 700. ", 3000)));
        Check(flood.Partial && flood.Cells.Count == 1 && flood.Summary.Contains("first 40"), "a long reply is read only up to the reference and character limits");
    }

    public static async Task Run(string folder)
    {
        var workbook = SalesData.Analyze("returns.xlsx", Workbook(false));
        var cell = workbook.Totals.Single().Rows.Single();
        Check(workbook is { Sheet: "Returns", GrandTotal: -2, RevenueHeaderCell: "B1" } && cell is { Row: 7, RevenueCell: "B7", RegionCell: "D7" }, "Excel values trace to the original cells across gaps in rows and columns");
        try { SalesData.Analyze("returns.xlsx", Workbook(true)); throw new InvalidOperationException("Accepted a cached formula"); }
        catch (StoreException e) { Check(e.Error.Code == "sales_formula" && e.Message.Contains("B7"), "the workbook parser identifies the formula cell even when Excel cached a number"); }
        ReplyChecks();

        await using var b = await CheckpointI.NewBench(folder);
        const string name = "sales.csv";
        const string csv = "Region,Revenue,Comment\r\nFrance,90,\"quoted, value\"\r\nFrance,90,\"another\nline\"\r\nUK,-27.50,refund\r\nUK,-4.65,refund\r\n";
        var unrelated = b.Task(SalesData.TaskTitle(name));
        var initial = await b.W.ImportSalesAsync(b.Db, Id(), b.Project, name, Encoding.UTF8.GetBytes(csv));
        var original = SalesData.Open(b.Db, initial.Id);
        string task = original.TaskId;
        Check(task != unrelated && original.Report?.Totals.Single(g => g.Region == "UK") is { Total: -32.15m } uk && uk.Rows.Select(r => r.RevenueCell).SequenceEqual(["B4", "B5"]), "a quoted CSV yields signed decimal totals and its own task despite a title collision");

        int cap = 0;
        await CheckpointI.LocalTeam(b, answer: r =>
        {
            Interlocked.Exchange(ref cap, r.Json?["options"]?["num_predict"]?.GetValue<int>() ?? 0);
            return CheckpointI.Text(r, $"Fixture reply from {r.Model}: UK is **B4** = -27.50 plus **B5** = -4.65, total -32.15. France is 180.", 120);
        });
        await b.W.AssignRoleAsync(b.Db, Id(), b.Project, "planner", b.LocalConn!, "spare:1");
        await b.W.SetProjectSettingsAsync(b.Db, Id(), b.Settings with { MaxConcurrency = 2, MaxOutputTokens = 64 });
        var hub = CheckpointK.NewHub(b.W, Path.Combine(folder, "layouts"));
        await hub.OpenAsync(b.Db, "Atlas");
        hub.SelectedTask = hub.Tasks.Single(t => t.Id == task);
        await CheckpointJ.Until(() => hub.SalesRows.Count == 2 && hub.AnalystChoices.Count == 3);
        var negative = hub.SalesRows.Single(r => r.Region == "UK");
        var positive = hub.SalesRows.Single(r => r.Region == "France");
        Check(negative.BarWidth > 0 && Math.Abs(negative.BarLeft + negative.BarWidth - positive.BarLeft) < 0.001 && hub.SelectedAnalyst != null, "the positive and negative bars meet at zero and an assigned local model is selected");
        hub.SelectedSalesRow = negative;
        Check(hub.SalesTrace.Contains("B4") && hub.SalesTrace.Contains("B5") && hub.SalesTrace.Contains("-32.15"), "selecting the bar exposes both revenue cells and the signed sum");
        hub.SelectedAnalyst = hub.AnalystChoices.Single(r => r.StartsWith("reviewer"));
        const string question = "Which two cells make up this total?";
        hub.SalesQuestion = question;
        var sending = hub.AskSalesCommand.RunAsync();
        await CheckpointJ.Until(() => Volatile.Read(ref cap) != 0);
        hub.SelectedSalesRow = positive;
        hub.SalesQuestion = question;
        await sending;
        Check(cap == 64 && hub.SelectedSalesRow?.Region == "France" && hub.SalesQuestion == question && hub.SalesAnswers.Count == 0, "a delayed model reply respects the token cap and leaves the other figure’s identical draft alone");
        hub.SelectedSalesRow = hub.SalesRows.Single(r => r.Region == "UK");
        await CheckpointJ.Until(() => hub.SalesAnswers.Count == 1);
        Check(hub.SalesAnswers.Single() is { A.Model: "reviewer-b:2" } ans && ans.VerifiedFigure.Contains("-32.15") && ans.VerifiedFigure.Contains("B5 = -4.65"), "the saved reply names the selected reviewer and sits beside the verified total");
        var ukAnswer = hub.SalesAnswers.Single();
        Check(ukAnswer.Answer.StartsWith("Fixture reply from reviewer-b:2: UK is **B4**") && ukAnswer.Checks.Count == 2 && ukAnswer.Checks.All(c => c.State == SalesCheck.Matches)
              && ukAnswer.Checks[0].Note.StartsWith("B4 = -27.50") && ukAnswer.CheckSummary.StartsWith("2 values match"),
            "the correct UK reply keeps its text, both cells match and the France total in it is not flagged");
        string reviewerName = hub.SelectedAnalyst!.Split(" · ")[0];
        Check(hub.SalesAskStatus == $"The {reviewerName}'s reply about UK is saved below." && ukAnswer.A.AskedOf.StartsWith($"the {reviewerName} (reviewer-b:2 on ") && !ukAnswer.A.AskedOf.Contains("analyst"),
            "the status and saved provenance use the project's role name and keep the model and destination");
        string packet = CheckpointJ.One<string>(b.Db, $"SELECT packet_text FROM doc_answers WHERE id='{ukAnswer.A.Id}'");
        Check(packet.Contains("\nRevision 1.\nFile: sales.csv (CSV, no worksheets), SHA-256 ") && !packet.Contains("sheet (the whole file)"), "the packet puts the revision and the file on their own lines");

        await b.W.UpdateTaskAsync(b.Db, Id(), task, hub.SelectedTask!.Revision, title: "Regional sales");
        string downstream = b.Task("Publish the figures");
        await b.W.AddDependencyAsync(b.Db, Id(), downstream, task, 0);
        await b.W.DecideOutputAsync(b.Db, Id(), task, initial.Id, 1, 1, "accepted", null);
        var changed = Encoding.UTF8.GetBytes(csv.Replace("-4.65", "-2.00"));
        string cmd = Id();
        var second = await b.W.ImportSalesAsync(b.Db, cmd, b.Project, name, changed);
        var duplicate = await b.W.ImportSalesAsync(b.Db, cmd, b.Project, name, changed);
        var current = SalesData.Open(b.Db, second.Id);
        var board = new ProjectReader(b.Db).Tasks(b.Project);
        Check(current.TaskId == task && duplicate.Id == second.Id && current.Revision == 2 && board.Single(t => t.Id == task) is { Title: "Regional sales", Status: "open" }, "reimport finds the renamed dashboard, creates one revision and reopens its accepted task");
        Check(current.Report!.Totals.Single(g => g.Region == "UK").Total == -29.50m && current.Answers.Count == 0 && SalesData.Open(b.Db, initial.Id).Answers.Count == 1, "reimport retains the old evidence and starts the revised figure with its own answer history");
        var older = SalesData.Open(b.Db, initial.Id);
        string oldReply = older.Answers.Single().Answer;
        Check(SalesData.CheckReply(older.Report!, "UK", oldReply).Cells.All(c => c.State == SalesCheck.Matches)
              && SalesData.CheckReply(current.Report!, "UK", oldReply).Cells.Single(c => c.State == SalesCheck.Differs).Note.Contains("B5 = -2.00"),
            "an older saved answer is checked against its own revision, and the same text would differ against the reimported file");
        var blocked = await CheckpointJ.Refused(() => b.W.MoveTaskAsync(b.Db, Id(), downstream, "in_progress", board.Single(t => t.Id == downstream).Revision));
        Check(blocked.Message.Contains("Regional sales"), "work depending on the dashboard waits for the owner's decision on the new revision");

        const string message = "Where does the UK total come from?";
        var previews = await b.W.PreviewInstructionAsync(b.Db, task, ["everyone"], message);
        Check(previews.Count == 3 && previews.All(p => p.PacketText.Contains("B4=-27.50") && p.PacketText.Contains("Largest value: B5=-2.00")), "all three local recipients preview source cells from the changed file");
        var result = await b.W.SendInstructionAsync(b.Db, Id(), task, ["everyone"], message, previews.ToDictionary(p => p.Role, p => p.Binding));
        Check(result.Attempts.Count == 3 && result.Attempts.All(a => a.Error == null), "Everyone admits three recipients with only two slots");
        await CheckpointJ.Until(() => RunEngine.ForTask(b.Db, task).Count(a => a.InstructionId == result.Instruction.Id && a.Status == "completed") == 3);
        var channel = Channel.Read(b.Db, b.Project, 0, 200).Messages;
        Check(channel.Count(m => m.Kind == "attempt_finished" && m.Text.StartsWith("Fixture reply")) == 3 && channel.Any(m => m.Actor == "Sales import" && m.ActorKind == "system"), "the team channel lists all three replies under their real roles and attributes the dashboard to the importer");
        Check(CheckpointJ.One<int>(b.Db, $"SELECT max(revision) FROM outputs WHERE task_id='{task}'") == 2, "a conversation cannot replace the workbook dashboard with a model's text");
        await CheckpointI.CloudTeam(b);
        int requests = b.Gateway.Requests;
        var denied = await CheckpointJ.Refused(() => b.W.AskSalesFigureAsync(b.Db, Id(), b.Project, second.Id, "UK", question, "builder"));
        Check(denied.Code == "sales_cloud" && b.Gateway.Requests == requests, "a cloud-assigned analyst cannot receive the spreadsheet question or its source cells");
    }
}
