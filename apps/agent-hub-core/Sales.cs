using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace LocalMind.AgentHub.Core;

/// <summary>One data row that went into a region's total, with the cells it came from.</summary>
public sealed record SalesRow(int Row, string RegionCell, string Region, string RevenueCell, string RevenueText, decimal Revenue)
{
    public string TraceLine => $"Row {Row}: {RegionCell} “{Region}”, {RevenueCell} = {RevenueText}";
}

public sealed record SalesTotal(string Region, decimal Total, IReadOnlyList<SalesRow> Rows)
{
    public SalesRow LargestRow => Rows.MaxBy(r => r.Revenue)!;

    /// <summary>The sum written out, so the owner can redo it: "120.50 + -20 + 300 = 400.50".</summary>
    public string Calculation => string.Join(" + ", Rows.Select(r => r.Revenue.ToString(CultureInfo.InvariantCulture))) + " = " + Total.ToString(CultureInfo.InvariantCulture);
}

/// <summary>What one source file holds, computed by code from its bytes. No model is involved.</summary>
public sealed record SalesColumn(string Cell, string Name)
{
    public override string ToString() => $"{Cell} · {Name}";
}
public sealed record SalesMapping(string RegionCell, string RevenueCell);
public sealed record SalesHeaders(string Sheet, IReadOnlyList<SalesColumn> Columns);

public sealed record SalesReport(string FileName, string Format, string Sheet, string Sha256, long Bytes, IReadOnlyList<SalesTotal> Totals, decimal GrandTotal, int DataRows, int BlankRows,
                                 string RegionHeaderCell, string RevenueHeaderCell, string RegionHeader = "Region", string RevenueHeader = "Revenue", SalesMapping? Mapping = null);

/// <summary>A stored sales deliverable, re-read from its immutable source copy. Report is null when the source cannot be trusted, and Problem says why.</summary>
public sealed record SalesView(string OutputId, string TaskId, string ProjectId, int Revision, SalesReport? Report, string? Problem, IReadOnlyList<SalesAnswer> Answers);

/// <summary>A question the owner asked a role about one figure, and the model's reply. The reply is model text; the figure is not.</summary>
public sealed record SalesAnswer(string Id, string Region, string Question, string Answer, string Model, string AskedOf, string CreatedAt);

/// <summary>How one cell named in a model reply compares with the stored file.</summary>
public enum SalesCheck { Matches, Differs, Found, NotChecked }

/// <summary>One cell reference from a model reply, looked up in the stored file by code. Note says what the file holds and how the reply compares.</summary>
public sealed record SalesCellCheck(string Quoted, SalesCheck State, string Note, string? Cell = null)
{
    public string Label => State switch { SalesCheck.Matches => "Matches the file", SalesCheck.Differs => "Differs from the file", SalesCheck.Found => "In the file", _ => "Not checked" };
    public bool IsDiscrepancy => State == SalesCheck.Differs;
    public bool IsMatch => State == SalesCheck.Matches;
    public string AutomationName => $"{Label}: {Note}";
}

/// <summary>The cells a reply names, checked against one revision. Prose without a cell reference is never checked.</summary>
public sealed record SalesReplyCheck(IReadOnlyList<SalesCellCheck> Cells, bool Partial)
{
    public static readonly SalesReplyCheck None = new([], false);

    public string Summary
    {
        get
        {
            if (Cells.Count == 0) return "This reply names no cell RoleCrew could look up in the file, so none of it was checked.";
            int differs = Cells.Count(c => c.State == SalesCheck.Differs), matches = Cells.Count(c => c.State == SalesCheck.Matches), skipped = Cells.Count(c => c.State == SalesCheck.NotChecked);
            var parts = new List<string>();
            if (differs > 0) parts.Add(differs == 1 ? "1 value in the reply differs from the file" : $"{differs} values in the reply differ from the file");
            if (matches > 0) parts.Add(matches == 1 ? "1 value matches the file" : $"{matches} values match the file");
            if (skipped > 0) parts.Add(skipped == 1 ? "1 reference could not be checked" : $"{skipped} references could not be checked");
            string head = parts.Count == 0 ? "The cells below were found in the file" : string.Join("; ", parts);
            return head + ". Only the cell values listed here were compared. The rest of the reply was not checked."
                + (Partial ? $" The reply is long, so only the first {SalesData.MaxReplyRefs} cell references in its first {SalesData.MaxReplyChars:N0} characters were read." : "");
        }
    }
}

/// <summary>
/// The first sales slice: Region and Revenue columns from one CSV file or a one-sheet .xlsx workbook, summed per region with decimal arithmetic.
/// Formulas and macros are never run; anything ambiguous is refused with the cell to fix. Parsing is bounded in bytes, rows and unpacked size.
/// </summary>
public static class SalesData
{
    public const long MaxFileBytes = 10 * 1024 * 1024;
    public const long MaxPartBytes = 64L * 1024 * 1024;  // one unpacked workbook part
    public const long MaxUnpackedBytes = 128L * 1024 * 1024; // all parts read from one workbook
    public const int MaxEntries = 2_000;
    public const int MaxRows = 100_000;
    public const int MaxColumns = 16_384;
    public const int MaxCellChars = 32_767;
    public const int MaxRegions = 1_000;
    public const string Engine = "sales-v1";
    private const string Fence = "```";
    private const string MappedEngine = "sales-v2";
    private const string SourceLang = "sales-source";

    private static StoreException Refuse(string code, string message, string recovery) => new(code, message, recovery);

    private sealed record Cell(string Ref, string Text, char Kind); // Kind: 's' text, 'n' number, 'b' boolean, 'e' error, 'd' date, 'f' formula
    private sealed record Line(int Row, Dictionary<int, Cell> Cells);

    // --- Reading the file ------------------------------------------------------------------------------------------

    /// <summary>Reads and totals one file. Every refusal names what is wrong and what to change.</summary>
    public static SalesReport Analyze(string fileName, byte[] bytes, SalesMapping? mapping = null)
    {
        var (format, sheet, lines) = ReadFile(fileName, bytes);
        return Total(Path.GetFileName(fileName), format, sheet, ProjectStore.Hash(bytes), bytes.LongLength, lines, mapping);
    }

    public static SalesHeaders Headers(string fileName, byte[] bytes)
    {
        var (_, sheet, lines) = ReadFile(fileName, bytes);
        var columns = Header(lines).Cells.OrderBy(pair => pair.Key).Select(pair => pair.Value)
            .Where(c => c.Kind != 'f' && c.Text.Trim().Length > 0)
            .Select(c => new SalesColumn(c.Ref, c.Text.Trim())).ToArray();
        return new(sheet, columns);
    }

    private static (string Format, string Sheet, List<Line> Lines) ReadFile(string fileName, byte[] bytes)
    {
        fileName = Path.GetFileName(fileName ?? "");
        if (fileName.Length is 0 or > 200 || fileName.Any(char.IsControl))
            throw Refuse("sales_bad_name", "The file name is empty, too long or has control characters.", "Rename the file to something shorter, then import it again.");
        if (bytes.Length == 0) throw Refuse("sales_empty", $"“{fileName}” is empty.", "Choose the file that holds your sales rows.");
        if (bytes.Length > MaxFileBytes)
            throw Refuse("sales_too_large", $"“{fileName}” is {bytes.Length / 1048576.0:0.#} MB. This version reads files up to {MaxFileBytes / 1048576} MB.", "Split the file or remove columns you do not need, then import it again.");
        bool zip = bytes.Length >= 4 && bytes[0] == 'P' && bytes[1] == 'K' && bytes[2] == 3 && bytes[3] == 4;
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".csv" when zip => throw Refuse("sales_not_csv", $"“{fileName}” is named .csv but is a packed workbook.", "Rename it to .xlsx, or export it from your spreadsheet as CSV."),
            ".csv" => ("CSV", "(the whole file)", ReadCsv(bytes)),
            ".xlsx" when !zip => throw Refuse("sales_not_xlsx", $"“{fileName}” is named .xlsx but is not an Excel workbook.", "Open it in your spreadsheet and save it as .xlsx or CSV, then import that."),
            ".xlsx" => ReadXlsx(bytes),
            ".xlsm" => throw Refuse("sales_macros", $"“{fileName}” is a macro-enabled workbook. RoleCrew does not open those, so no macro can run.", "Save a copy as .xlsx (no macros) or CSV, then import that."),
            ".xls" or ".xlsb" or ".ods" or ".numbers" => throw Refuse("sales_format", $"RoleCrew cannot read {ext} files.", "Save the sheet as .xlsx or CSV, then import that."),
            _ => throw Refuse("sales_format", $"“{fileName}” is not a CSV or .xlsx file.", "Choose a .csv or .xlsx file."),
        };
    }

    /// <summary>RFC 4180 records: comma separated, double quotes, doubled quotes inside quotes, line breaks inside quotes. Anything else is refused.</summary>
    private static List<Line> ReadCsv(byte[] bytes)
    {
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { throw Refuse("sales_encoding", "The CSV file is not UTF-8 text.", "Export it again as “CSV UTF-8”, then import that."); }
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        int firstBreak = text.IndexOfAny(['\r', '\n']);
        string first = firstBreak < 0 ? text : text[..firstBreak];
        if (!first.Contains(',') && (first.Contains(';') || first.Contains('\t')))
            throw Refuse("sales_delimiter", "The CSV uses semicolons or tabs between columns. RoleCrew reads commas only, so the columns would be guessed.", "Export it again with commas as the separator, then import it.");

        List<Line> lines = [];
        var cells = new Dictionary<int, Cell>();
        var field = new StringBuilder();
        int row = 1, col = 0, i = 0;
        bool quoted = false, wasQuoted = false;
        void EndField()
        {
            if (col >= MaxColumns) throw Refuse("sales_too_wide", $"Row {row} has more than {MaxColumns:N0} columns.", "Remove the extra columns, then import again.");
            if (field.Length > MaxCellChars) throw Refuse("sales_cell_too_long", $"Cell {Col(col)}{row} is longer than {MaxCellChars:N0} characters.", "Shorten it, then import again.");
            if (field.Length > 0) cells[col] = new($"{Col(col)}{row}", field.ToString(), 's');
            field.Clear(); col++; wasQuoted = false;
        }
        void EndRow()
        {
            EndField();
            lines.Add(new(row, cells));
            if (lines.Count > MaxRows + 1) throw Refuse("sales_too_many_rows", $"The file has more than {MaxRows:N0} rows.", "Split it into smaller files, then import them one at a time.");
            cells = []; row++; col = 0;
        }
        while (i < text.Length)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i += 2; continue; }
                if (c == '"') { quoted = false; wasQuoted = true; i++; continue; }
                field.Append(c); i++; continue;
            }
            if (wasQuoted && c is not (',' or '\r' or '\n'))
                throw Refuse("sales_csv_quotes", $"In row {row}, column {Col(col)} has text after its closing quote mark.", "Put the whole value inside the quotes, and double any quote mark inside it (\"\"), then import again.");
            if (c == '"')
            {
                if (field.Length > 0) throw Refuse("sales_csv_quotes", $"In row {row}, column {Col(col)} has a quote mark inside a value that is not quoted.", "Put the whole value in quotes and double the inner quote mark (\"\"), then import again.");
                quoted = true; i++; continue;
            }
            if (c == ',') { EndField(); i++; continue; }
            if (c is '\r' or '\n') { EndRow(); i += c == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1; continue; }
            field.Append(c); i++;
        }
        if (quoted) throw Refuse("sales_csv_quotes", $"A quoted value that starts in row {row} never ends.", "Add the missing closing quote mark, then import again.");
        if (field.Length > 0 || col > 0 || wasQuoted) EndRow();
        return lines;
    }

    private const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>A one-sheet .xlsx workbook. Cached formula results are not used: a formula in a column that counts is refused.</summary>
    private static (string, string, List<Line>) ReadXlsx(byte[] bytes)
    {
        ZipArchive zip;
        try { zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read); }
        catch (InvalidDataException) { throw Refuse("sales_not_xlsx", "The workbook is damaged and could not be opened.", "Open it in your spreadsheet, save it again as .xlsx, then import that."); }
        using (zip)
        {
            if (zip.Entries.Count > MaxEntries) throw Refuse("sales_workbook_complex", $"The workbook has more than {MaxEntries:N0} internal parts.", "Copy the sales sheet into a new workbook, save it as .xlsx or CSV, then import that.");
            if (zip.Entries.Any(e => e.FullName.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase)))
                throw Refuse("sales_macros", "The workbook contains macros. RoleCrew does not open those, so no macro can run.", "Save a copy without macros as .xlsx or CSV, then import that.");
            long budget = MaxUnpackedBytes;
            byte[]? Part(string name)
            {
                var e = zip.Entries.FirstOrDefault(x => string.Equals(x.FullName, name, StringComparison.OrdinalIgnoreCase));
                if (e == null) return null;
                using var s = e.Open();
                using var m = new MemoryStream();
                var buf = new byte[81920];
                int n;
                // The sizes in the zip directory can lie, so the bytes are counted as they are unpacked.
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    m.Write(buf, 0, n);
                    budget -= n;
                    if (m.Length > MaxPartBytes || budget < 0)
                        throw Refuse("sales_workbook_complex", "The workbook unpacks to more data than this version reads.", "Copy only the sales rows into a new workbook, save it as .xlsx or CSV, then import that.");
                }
                return m.ToArray();
            }
            XmlReader Xml(byte[] b) => XmlReader.Create(new MemoryStream(b), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true });

            var workbook = Part("xl/workbook.xml") ?? throw Refuse("sales_not_xlsx", "The workbook has no sheet list, so it is not a readable .xlsx file.", "Open it in your spreadsheet, save it again as .xlsx, then import that.");
            List<(string Name, string Rel)> sheets = [];
            try
            {
                using var r = Xml(workbook);
                while (r.Read())
                    if (r.NodeType == XmlNodeType.Element && r.LocalName == "sheet" && r.NamespaceURI == MainNs)
                        sheets.Add((r.GetAttribute("name") ?? "", r.GetAttribute("id", RelNs) ?? ""));
            }
            catch (XmlException) { throw Damaged(); }
            if (sheets.Count != 1)
                throw Refuse("sales_many_sheets", sheets.Count == 0 ? "The workbook has no sheets." : $"The workbook has {sheets.Count} sheets ({string.Join(", ", sheets.Take(6).Select(s => $"“{s.Name}”"))}{(sheets.Count > 6 ? ", …" : "")}). This version reads a workbook with one sheet, so it will not guess which one you mean.",
                    "Copy the sales sheet into a workbook of its own (or save it as CSV), then import that.");

            string? target = null;
            try
            {
                using var r = Xml(Part("xl/_rels/workbook.xml.rels") ?? throw Damaged());
                while (r.Read())
                    if (r.NodeType == XmlNodeType.Element && r.LocalName == "Relationship" && r.GetAttribute("Id") == sheets[0].Rel) target = r.GetAttribute("Target");
            }
            catch (XmlException) { throw Damaged(); }
            if (target is null || target.Contains("..") || target.Contains("://")) throw Damaged();
            string sheetPath = target.StartsWith('/') ? target[1..] : "xl/" + target;

            List<string> shared = [];
            if (Part("xl/sharedStrings.xml") is { } ss)
            {
                try
                {
                    using var r = Xml(ss);
                    while (r.Read())
                        if (r.NodeType == XmlNodeType.Element && r.LocalName == "si" && r.NamespaceURI == MainNs) shared.Add(RichText(r));
                }
                catch (XmlException) { throw Damaged(); }
            }

            List<Line> lines = [];
            try
            {
                using var r = Xml(Part(sheetPath) ?? throw Damaged());
                int lastRow = 0;
                while (r.Read())
                {
                    if (r.NodeType != XmlNodeType.Element || r.NamespaceURI != MainNs || r.LocalName != "row") continue;
                    int row = int.TryParse(r.GetAttribute("r"), NumberStyles.None, CultureInfo.InvariantCulture, out var rr) ? rr : lastRow + 1;
                    if (row <= lastRow || row > 1_048_576) throw Damaged();
                    lastRow = row;
                    var cells = new Dictionary<int, Cell>();
                    if (!r.IsEmptyElement)
                    {
                        int col = -1;
                        using var rowReader = r.ReadSubtree();
                        rowReader.Read();
                        while (rowReader.Read())
                        {
                            if (rowReader.NodeType != XmlNodeType.Element || rowReader.LocalName != "c") continue;
                            string? cref = rowReader.GetAttribute("r");
                            col = cref is null ? col + 1 : ColIndex(cref);
                            if (col < 0 || col >= MaxColumns) throw Damaged();
                            string type = rowReader.GetAttribute("t") ?? "n";
                            string? v = null, inline = null; bool formula = false;
                            if (!rowReader.IsEmptyElement)
                            {
                                using var cr = rowReader.ReadSubtree();
                                cr.Read(); cr.Read();
                                // ReadElementContentAsString and Skip already move to the next node, so only the other branches call Read.
                                while (!cr.EOF)
                                {
                                    if (cr.NodeType == XmlNodeType.Element && cr.LocalName == "f") { formula = true; cr.Skip(); }
                                    else if (cr.NodeType == XmlNodeType.Element && cr.LocalName == "v") v = cr.ReadElementContentAsString();
                                    else if (cr.NodeType == XmlNodeType.Element && cr.LocalName == "is") { inline = RichText(cr); cr.Read(); }
                                    else cr.Read();
                                }
                            }
                            string text = type switch
                            {
                                "s" => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var si) && si < shared.Count ? shared[si] : throw Damaged(),
                                "inlineStr" => inline ?? "",
                                _ => v ?? "",
                            };
                            if (text.Length > MaxCellChars) throw Refuse("sales_cell_too_long", $"Cell {Col(col)}{row} is longer than {MaxCellChars:N0} characters.", "Shorten it, then import again.");
                            char kind = formula ? 'f' : type switch { "s" or "inlineStr" or "str" => 's', "b" => 'b', "e" => 'e', "d" => 'd', _ => 'n' };
                            if (text.Length > 0 || formula) cells[col] = new($"{Col(col)}{row}", text, kind);
                        }
                    }
                    lines.Add(new(row, cells));
                    if (lines.Count > MaxRows + 1) throw Refuse("sales_too_many_rows", $"The sheet has more than {MaxRows:N0} rows.", "Split it into smaller files, then import them one at a time.");
                }
            }
            catch (XmlException) { throw Damaged(); }
            return ("Excel workbook (.xlsx)", sheets[0].Name, lines);
        }

        static StoreException Damaged() => Refuse("sales_not_xlsx", "Part of the workbook could not be read.", "Open it in your spreadsheet, save it again as .xlsx, then import that.");
    }

    /// <summary>The text of a shared or inline string: every t element, without phonetic hints.</summary>
    private static string RichText(XmlReader r)
    {
        if (r.IsEmptyElement) return "";
        var sb = new StringBuilder();
        using var sub = r.ReadSubtree();
        sub.Read(); sub.Read();
        while (!sub.EOF && sb.Length <= MaxCellChars)
        {
            if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "rPh") sub.Skip();
            else if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "t") sb.Append(sub.ReadElementContentAsString());
            else sub.Read();
        }
        return sb.ToString();
    }

    internal static string Col(int index)
    {
        string s = "";
        for (int n = index + 1; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
        return s;
    }

    private static int ColIndex(string cellRef)
    {
        int n = 0, i = 0;
        for (; i < cellRef.Length && char.IsAsciiLetterUpper(cellRef[i]); i++) n = n * 26 + (cellRef[i] - 'A' + 1);
        return i == 0 || n > MaxColumns ? -1 : n - 1;
    }

    // --- Totalling ---------------------------------------------------------------------------------------------------

    private static readonly Regex Plain = new(@"^-?(\d{1,3}(,\d{3})+|\d+)(\.\d+)?$", RegexOptions.CultureInvariant);

    private static Line Header(List<Line> lines) =>
        lines.FirstOrDefault(l => l.Cells.Values.Any(c => c.Text.Trim().Length > 0))
            ?? throw Refuse("sales_no_rows", "The file has no rows.", "Choose the file that holds your sales rows.");

    private static SalesReport Total(string fileName, string format, string sheet, string sha, long size, List<Line> lines, SalesMapping? mapping)
    {
        var header = Header(lines);
        int MappedColumn(string cell)
        {
            foreach (var (index, entry) in header.Cells)
                if (entry.Ref == cell && entry.Kind != 'f' && entry.Text.Trim().Length > 0) return index;
            throw Refuse("sales_invalid_mapping", $"“{cell}” is not an available header in this sheet.", "Choose a column from the header row.");
        }
        int Column(string name)
        {
            var exact = header.Cells.Where(kv => kv.Value.Text.Trim() == name).ToList();
            if (exact.Count > 1)
                throw Refuse("sales_ambiguous_column", $"Row {header.Row} has two columns named {name} ({exact[0].Value.Ref} and {exact[1].Value.Ref}), so it is not clear which one to add up.", $"Rename or remove one of them so only one column is called {name}, then import again.");
            if (exact.Count == 1) return exact[0].Key;
            var near = header.Cells.Values.FirstOrDefault(c => string.Equals(c.Text.Trim(), name, StringComparison.OrdinalIgnoreCase));
            string found = string.Join(", ", header.Cells.OrderBy(kv => kv.Key).Take(12).Select(kv => $"“{kv.Value.Text.Trim()}”"));
            throw Refuse("sales_missing_column", near != null
                    ? $"Cell {near.Ref} says “{near.Text.Trim()}”. RoleCrew needs a column named exactly {name}."
                    : $"There is no column named {name} in the header row (row {header.Row}). It has: {found}.",
                $"Name the header cell exactly {name}, then import again.");
        }
        int regionCol = mapping == null ? Column("Region") : MappedColumn(mapping.RegionCell);
        int revenueCol = mapping == null ? Column("Revenue") : MappedColumn(mapping.RevenueCell);
        if (regionCol == revenueCol) throw Refuse("sales_invalid_mapping", "Region and revenue use the same column.", "Choose a different column for each.");

        Dictionary<string, List<SalesRow>> groups = new(StringComparer.Ordinal);
        Dictionary<string, (string Exact, string Cell)> spelled = new(StringComparer.Ordinal);
        int blank = 0, data = 0;
        foreach (var line in lines.Where(l => l.Row > header.Row))
        {
            var region = line.Cells.GetValueOrDefault(regionCol);
            var revenue = line.Cells.GetValueOrDefault(revenueCol);
            string regionRef = $"{Col(regionCol)}{line.Row}", revenueRef = $"{Col(revenueCol)}{line.Row}";
            string regionText = region?.Text.Trim() ?? "", revenueText = revenue?.Text.Trim() ?? "";
            if (region?.Kind == 'f' || revenue?.Kind == 'f')
                throw Refuse("sales_formula", $"Cell {(region?.Kind == 'f' ? regionRef : revenueRef)} holds a formula. RoleCrew does not calculate formulas, and will not trust the value the spreadsheet saved last.",
                    "Replace the formulas with their values (copy, then Paste values), save, and import again.");
            if (regionText.Length == 0 && revenueText.Length == 0) { blank++; continue; }
            if (regionText.Length == 0) throw Refuse("sales_missing_region", $"Row {line.Row} has a Revenue ({revenueRef}) but no Region ({regionRef}).", "Fill in the region or delete the row, then import again.");
            if (revenueText.Length == 0) throw Refuse("sales_missing_revenue", $"Row {line.Row} has a Region ({regionRef}) but no Revenue ({revenueRef}).", "Fill in the revenue (0 if there was none) or delete the row, then import again.");
            if (regionText.Length > 200 || regionText.Any(char.IsControl)) throw Refuse("sales_bad_region", $"The region in {regionRef} is longer than 200 characters or has line breaks.", "Shorten it to one line, then import again.");
            if (revenue!.Kind is 'e' or 'b' or 'd') throw Refuse("sales_bad_revenue", $"Revenue in {revenueRef} is {(revenue.Kind == 'e' ? "an error value" : revenue.Kind == 'b' ? "TRUE or FALSE" : "a date")}, not an amount.", "Type the amount as a number, then import again.");
            decimal amount = Amount(revenueText, revenue.Kind, revenueRef);

            string key = string.Join(' ', regionText.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
            if (spelled.TryGetValue(key, out var seen) && seen.Exact != regionText)
                throw Refuse("sales_region_spelling", $"“{seen.Exact}” ({seen.Cell}) and “{regionText}” ({regionRef}) differ only in capitals or spaces, so it is not clear whether they are one region.",
                    "Write the region the same way in every row, then import again.");
            spelled.TryAdd(key, (regionText, regionRef));
            if (!groups.TryGetValue(regionText, out var list))
            {
                if (groups.Count >= MaxRegions) throw Refuse("sales_too_many_regions", $"The file has more than {MaxRegions:N0} regions.", "Check that the Region column holds region names, then import again.");
                groups[regionText] = list = [];
            }
            list.Add(new(line.Row, regionRef, regionText, revenueRef, revenue.Text.Trim(), amount));
            data++;
        }
        if (data == 0) throw Refuse("sales_no_rows", "The header row was found, but no row below it has a Region and a Revenue.", "Add the sales rows under the header, then import again.");
        try
        {
            var totals = groups.OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new SalesTotal(g.Key, g.Value.Aggregate(0m, (s, r) => s + r.Revenue), g.Value)).ToList();
            return new(fileName, format, sheet, sha, size, totals, totals.Aggregate(0m, (s, t) => s + t.Total), data, blank,
                       header.Cells[regionCol].Ref, header.Cells[revenueCol].Ref,
                       header.Cells[regionCol].Text.Trim(), header.Cells[revenueCol].Text.Trim(), mapping);
        }
        catch (OverflowException) { throw Refuse("sales_overflow", "The revenue values add up to more than RoleCrew can hold exactly.", "Check the Revenue column for misplaced digits, then import again."); }
    }

    /// <summary>A number written plainly: digits, an optional leading minus, an optional dot for decimals and commas between thousands. Workbook numbers may use an exponent.</summary>
    private static decimal Amount(string text, char kind, string cell)
    {
        if (kind == 'n' && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var stored)) return stored;
        if (Plain.IsMatch(text) && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var d)) return d;
        if (text.IndexOfAny(['$', '€', '£', '¥', '₹']) >= 0)
            throw Refuse("sales_bad_revenue", $"Revenue in {cell} is “{text}”, with a currency symbol.", "Remove currency symbols from the Revenue column, keeping one currency for the whole file, then import again.");
        if (text.StartsWith('(') && text.EndsWith(')'))
            throw Refuse("sales_bad_revenue", $"Revenue in {cell} is “{text}”. Brackets can mean a negative amount or a note, so RoleCrew will not guess.", $"Write negative amounts with a minus sign (for example -{text.Trim('(', ')')}), then import again.");
        throw Refuse("sales_bad_revenue", $"Revenue in {cell} is “{text}”, which is not a plain number.", "Use digits with an optional minus sign and a dot for decimals (for example -1250.50), then import again.");
    }

    // --- The deliverable -----------------------------------------------------------------------------------------------

    internal const string ImportAuthor = "sales import (computed, no model)";

    public static string TaskTitle(string fileName) => "Sales by region · " + (fileName.Length > 150 ? fileName[..150] + "…" : fileName);

    /// <summary>The text of the output revision: a table anyone can read, a chart block the inspector draws, and a source block that ties the figures to the stored file.</summary>
    public static string Deliverable(SalesReport r, string blobPath)
    {
        static string N(decimal d) => d.ToString(CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        sb.Append($"Sales by region from “{r.FileName}”\n");
        sb.Append($"Summary: {r.Totals.Count} region{(r.Totals.Count == 1 ? "" : "s")}, {r.DataRows} row{(r.DataRows == 1 ? "" : "s")}, total revenue {N(r.GrandTotal)}.\n");
        sb.Append($"Source: {r.FileName} · {r.Format} · sheet {r.Sheet} · SHA-256 {r.Sha256}\n");
        sb.Append($"Method: RoleCrew added up “{r.RevenueHeader}” ({r.RevenueHeaderCell}) for each value of “{r.RegionHeader}” ({r.RegionHeaderCell}) exactly as written, with decimal arithmetic and no rounding. No model wrote these figures.\n");
        if (r.BlankRows > 0) sb.Append($"Skipped: {r.BlankRows} row{(r.BlankRows == 1 ? "" : "s")} with neither a region nor a revenue.\n");
        sb.Append("\nRegion | Revenue | Rows\n");
        foreach (var t in r.Totals) sb.Append($"{t.Region} | {N(t.Total)} | {t.Rows.Count}\n");
        sb.Append($"Total | {N(r.GrandTotal)} | {r.DataRows}\n");
        if (r.Totals.Count <= Visuals.MaxPoints && r.Totals.All(t => t.Region.Length <= 60))
        {
            var chart = new { type = "bar", title = "Revenue by region", unit = "", points = r.Totals.Select(t => new { label = t.Region, value = t.Total }) };
            sb.Append($"\n{Fence}chart\n{JsonSerializer.Serialize(chart)}\n{Fence}\n");
        }
        else sb.Append($"\nThe chart is left out: it shows at most {Visuals.MaxPoints} regions with names of up to 60 characters.\n");
        var source = new { engine = r.Mapping == null ? Engine : MappedEngine, columns = r.Mapping, file = r.FileName, sha256 = r.Sha256, blob = blobPath, sheet = r.Sheet, totals = r.Totals.Select(t => new { region = t.Region, total = N(t.Total) }) };
        sb.Append($"\n{Fence}{SourceLang}\n{JsonSerializer.Serialize(source)}\n{Fence}\n");
        return sb.ToString();
    }

    public static bool IsDeliverable(string? text) => text != null && text.Contains(Fence + SourceLang + "\n", StringComparison.Ordinal);

    private sealed record SourceBlock(string Engine, string File, string Sha256, string Blob, string Sheet, IReadOnlyList<SourceTotal> Totals, SalesMapping? Columns = null);
    private sealed record SourceTotal(string Region, string Total);

    private static SourceBlock? ReadSource(string text)
    {
        int at = text.IndexOf(Fence + SourceLang + "\n", StringComparison.Ordinal);
        if (at < 0) return null;
        int start = at + Fence.Length + SourceLang.Length + 1, end = text.IndexOf("\n" + Fence, start, StringComparison.Ordinal);
        if (end < 0) return null;
        try { return JsonSerializer.Deserialize<SourceBlock>(text[start..end], Protocol.Json); }
        catch (JsonException) { return null; }
    }

    // --- Storing and re-reading ----------------------------------------------------------------------------------------

    /// <summary>
    /// Owner command: reads the file, keeps an exact copy named by its hash, and adds a review-gated revision to “Sales by region · file” in the project.
    /// A refused file writes nothing. The same command ID returns the first answer.
    /// </summary>
    public static CommandResult Import(string workspace, string commandId, string projectId, string fileName, byte[] bytes, Func<string> newId, SalesMapping? mapping = null)
    {
        if (TaskStore.CommandStatus(workspace, commandId) is { } done) return done;
        var report = Analyze(fileName, bytes, mapping);
        string ext = report.Format == "CSV" ? ".csv" : ".xlsx";
        string blob = $"blobs/sales-{report.Sha256}{ext}";
        string full = Path.Combine(Reader.Dir(workspace), blob.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        if (!File.Exists(full) || ProjectStore.Hash(File.ReadAllBytes(full)) != report.Sha256)
        {
            string temp = full + "." + newId() + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, full, true);
        }
        string text = Deliverable(report, blob);
        string title = TaskTitle(report.FileName);
        return TaskStore.Run(workspace, commandId, "output_proposed", db =>
        {
            if (TaskStore.Scalar<long>(db, "SELECT count(*) FROM projects WHERE id=$p", ("$p", projectId)) == 0)
                throw Refuse("not_found", "That project no longer exists.", "Reload the workspace.");
            // The source name is part of the immutable import. Owners can rename a dashboard or give another task the same title.
            string? task = Reader.Rows(db, """
                SELECT t.id, o.text FROM tasks t JOIN outputs o ON o.task_id=t.id
                WHERE t.project_id=$p AND t.status<>'cancelled' AND o.author_role=$author AND o.blob_path IS NOT NULL
                ORDER BY o.rowid DESC
                """, ("$p", projectId), ("$author", ImportAuthor))
                .FirstOrDefault(row => string.Equals(ReadSource(Reader.S(row[1]))?.File, report.FileName, StringComparison.Ordinal))?[0] as string;
            if (task == null)
            {
                task = newId();
                TaskStore.Exec(db, "INSERT INTO tasks(id,project_id,title,status,created_at,revision,outcome,owner,review_required) VALUES($i,$p,$t,'open',$at,0,$o,NULL,1)",
                    ("$i", task), ("$p", projectId), ("$t", title), ("$at", DateTime.UtcNow.ToString("O")), ("$o", "Revenue totals by region from the imported file, checked by you before they are accepted."));
            }
            else
            {
                TaskStore.Exec(db, "UPDATE tasks SET status='open',review_required=1,revision=revision+1 WHERE id=$t", ("$t", task));
            }
            int n = (TaskStore.Scalar<int?>(db, "SELECT max(revision) FROM outputs WHERE task_id=$t", ("$t", task)) ?? 0) + 1;
            string id = newId();
            byte[] utf8 = Encoding.UTF8.GetBytes(text);
            TaskStore.Exec(db, "INSERT INTO outputs(id,task_id,revision,text,author_role,accepted_by,created_at,run_id,content_hash,kind,blob_path,byte_size) VALUES($i,$t,$n,$x,$a,NULL,$at,NULL,$h,'text',$b,$z)",
                ("$i", id), ("$t", task), ("$n", n), ("$x", text), ("$a", ImportAuthor), ("$at", DateTime.UtcNow.ToString("O")), ("$h", ProjectStore.Hash(utf8)), ("$b", blob), ("$z", utf8.Length));
            return new(id, n, task, null, null, task);
        });
    }

    /// <summary>
    /// Read-only: a stored deliverable with its rows, recomputed from the immutable copy of the source and checked against the figures the revision recorded.
    /// When the copy is missing or changed, or this build adds up differently, the figures are not offered for inspection and Problem says why.
    /// </summary>
    public static SalesView Open(string workspace, string outputId)
    {
        using var db = Reader.Open(workspace);
        var row = Reader.Rows(db, "SELECT o.task_id, t.project_id, o.revision, o.text, o.content_hash, o.blob_path FROM outputs o JOIN tasks t ON t.id=o.task_id WHERE o.id=$i", ("$i", outputId)).FirstOrDefault()
            ?? throw Refuse("not_found", "That revision no longer exists.", "Reload the board.");
        string task = Reader.S(row[0]), project = Reader.S(row[1]), text = Reader.S(row[3]);
        int revision = Reader.I(row[2]);
        var answers = Answers(db, outputId);
        SalesView Bad(string why) => new(outputId, task, project, revision, null, why, answers);
        if (ProjectStore.Hash(Encoding.UTF8.GetBytes(text)) != Reader.S(row[4])) return Bad("The stored revision does not match the hash recorded when it was saved, so its figures are not shown.");
        if (ReadSource(text) is not { } src || src.Engine is not (Engine or MappedEngine) || (src.Engine == MappedEngine) != (src.Columns != null)) return Bad("This revision does not say which file it came from, so its figures cannot be traced.");
        if (src.Sha256 is not { Length: 64 } || !src.Sha256.All(Uri.IsHexDigit) || src.File == null || src.Totals == null ||
            src.Blob != $"blobs/sales-{src.Sha256}{Path.GetExtension(src.File).ToLowerInvariant()}" || row[5] as string != src.Blob)
            return Bad("This revision points at a source copy outside the workspace, so it was not opened.");
        string full = Path.Combine(Reader.Dir(workspace), src.Blob.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(full)) return Bad($"The stored copy of “{src.File}” is missing from the workspace, so the rows behind these figures cannot be shown.");
        if (new FileInfo(full).Length > MaxFileBytes) return Bad($"The stored copy of “{src.File}” is larger than the import limit, so it was not opened.");
        byte[] bytes = File.ReadAllBytes(full);
        if (ProjectStore.Hash(bytes) != src.Sha256) return Bad($"The stored copy of “{src.File}” no longer matches the file that was imported, so its rows are not shown.");
        SalesReport report;
        try { report = Analyze(src.File, bytes, src.Columns); }
        catch (StoreException e) { return Bad($"The stored copy of “{src.File}” could not be read again: {e.Message}"); }
        bool same = report.Totals.Count == src.Totals.Count && report.Totals.Zip(src.Totals).All(p => p.First.Region == p.Second.Region && p.First.Total.ToString(CultureInfo.InvariantCulture) == p.Second.Total);
        if (!same) return Bad("Reading the stored file again gives different totals from the ones this revision recorded, so neither is shown as traced.");
        return new(outputId, task, project, revision, report, null, answers);
    }

    internal static PacketSection? EvidenceForHandoff(Microsoft.Data.Sqlite.SqliteConnection db, string taskId)
    {
        var id = TaskStore.Scalar<string>(db, "SELECT id FROM outputs WHERE task_id=$t AND author_role=$a AND blob_path IS NOT NULL ORDER BY revision DESC LIMIT 1",
            ("$t", taskId), ("$a", ImportAuthor));
        if (id == null) return null;
        var view = Open(db.DataSource, id);
        if (view.Report is not { } report)
            throw Refuse("sales_untraceable", view.Problem ?? "The source workbook could not be verified.", "Restore the source or import the workbook again.");

        var lines = new List<string>
        {
            report.Format == "CSV" ? $"File: {report.FileName} (CSV, no worksheets)" : $"Workbook: {report.FileName}\nWorksheet: {report.Sheet}",
            "Regional totals are calculated sums. They have no source cell.",
        };
        foreach (var group in report.Totals)
        {
            var largest = group.LargestRow;
            lines.Add($"{group.Region}: total {group.Total.ToString(CultureInfo.InvariantCulture)} over {group.Rows.Count} rows. Largest value: {largest.RevenueCell}={largest.Revenue.ToString(CultureInfo.InvariantCulture)}.");
            lines.Add(string.Join(", ", group.Rows.Take(12).Select(r => $"{r.RevenueCell}={r.RevenueText}")));
            if (group.Rows.Count > 12) lines.Add($"Showing 12 of {group.Rows.Count} contributions.");
        }
        return new("Verified spreadsheet cells", string.Join("\n", lines), 0, id, view.Revision, false);
    }

    // Answers about a figure share the documents' answer table under their own status; the packet's first line names the output and region.
    internal const string AnswerStatus = "sales_figure";
    internal static string AnswerKey(string outputId) => $"Figure: output {outputId} · region ";

    private static List<SalesAnswer> Answers(Microsoft.Data.Sqlite.SqliteConnection db, string outputId)
    {
        string key = AnswerKey(outputId);
        return [.. Reader.Rows(db, "SELECT id, packet_text, question, answer, model, destination, created_at FROM doc_answers WHERE status=$s AND substr(packet_text,1,length($k))=$k ORDER BY created_at, rowid",
            ("$s", AnswerStatus), ("$k", key)).Select(r => new SalesAnswer(Reader.S(r[0]), Reader.S(r[1])[key.Length..].Split('\n')[0], Reader.S(r[2]), Reader.S(r[3]), Reader.S(r[4]), Reader.S(r[5]), Reader.S(r[6])))];
    }

    // --- Checking a model reply against the file -----------------------------------------------------------------------

    public const int MaxReplyChars = 20_000;
    public const int MaxReplyRefs = 40;
    private const RegexOptions Words = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex MarkdownMarks = new(@"\\(?=[\\`*_~\[\]!])|\*+|`+|~~|(?<!\w)__|__(?!\w)", RegexOptions.CultureInvariant);
    // A1 references, optionally qualified: Sheet1!J126, 'Q1 sales'!$J$126, [book.xlsx]Sheet1!J126, '[book.xlsx]Sheet1'!J126.
    private static readonly Regex CellRef = new(@"(?<![\w$.!'\]])(?:(?:'(?<qs>[^'\n]{1,200})'|(?<bk>\[[^\]\n]{1,200}\])?(?<ps>[A-Za-z_][\w.\-]{0,99}))!)?\$?(?<col>[A-Z]{1,3})\$?(?<row>[1-9][0-9]{0,6})(?!\w|[.,]\d)", RegexOptions.CultureInvariant);
    private static readonly Regex CellWord = new(@"\bcells?(?:\s+address(?:es)?)?\s*[:#]?\s*$", Words);
    private static readonly Regex Joined = new(@"^\s*(?:,|\+|&|:|–|-|and|or|to|through)?\s*(?:,|and)?\s*$", Words);
    // A value stated right after the reference: "J126 = 1017338", "J126, which contains the value 1017338", "J126 (−4.65)", or a following "Value: …" line.
    private static readonly Regex Claim = new(@"^[\s,|]*(?:[-•]\s+)?(?:(?:which|that)\s+)?(?:(?:contains|holds|has|is|was|equals|shows|reads)\s+)?(?:(?:the|a)\s+)?(?:value\s*(?:of\s*)?)?(?:[=:(]\s*)?"
        + @"(?<amt>[-−]?[$€£]?[-−]?(?:\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:[.,]\d+)?))(?![\d.,]*\d|\s*(?:%|million|thousand|billion|bn\b|k\b|m\b))", Words);

    private static string ColumnOf(string cell) => cell[..cell.TakeWhile(char.IsAsciiLetterUpper).Count()];

    /// <summary>A cell named so it cannot be confused with the file name: Sheet1!J126, 'Q1 sales'!J126, or just B4 in a CSV file.</summary>
    public static string Where(SalesReport report, string cell) =>
        report.Format == "CSV" ? cell : (Regex.IsMatch(report.Sheet, @"^[A-Za-z_][\w.]*$") ? report.Sheet : "'" + report.Sheet.Replace("'", "''") + "'") + "!" + cell;

    /// <summary>Every region and revenue cell of a report by address. Build it once per revision; it holds one entry per cell read.</summary>
    public static Dictionary<string, SalesRow> CellIndex(SalesReport report)
    {
        var index = new Dictionary<string, SalesRow>(StringComparer.Ordinal);
        foreach (var row in report.Totals.SelectMany(t => t.Rows)) { index[row.RevenueCell] = row; index[row.RegionCell] = row; }
        return index;
    }

    /// <summary>
    /// Finds the cell references a model reply makes and looks each one up in the revision's own rows. A value is compared only when it is stated right next to
    /// the reference. Totals, reasoning and any other prose are not checked. Work is bounded by MaxReplyChars and MaxReplyRefs.
    /// </summary>
    public static SalesReplyCheck CheckReply(SalesReport report, string region, string reply, IReadOnlyDictionary<string, SalesRow>? index = null)
    {
        index ??= CellIndex(report);
        bool partial = reply.Length > MaxReplyChars;
        string text = MarkdownMarks.Replace(partial ? reply[..MaxReplyChars] : reply, "");
        string[] columns = [ColumnOf(report.RegionHeaderCell), ColumnOf(report.RevenueHeaderCell)];

        var refs = new List<(Match Ref, bool Joined)>();
        Match? previous = null;
        bool previousClear = false;
        for (var m = CellRef.Match(text); m.Success; m = m.NextMatch())
        {
            if (refs.Count == MaxReplyRefs) { partial = true; break; }
            int gap = previous == null ? -1 : previous.Index + previous.Length;
            bool joined = gap >= 0 && m.Index - gap <= 12 && Joined.IsMatch(text[gap..m.Index]);
            // shortcut: a bare token such as Q4 counts as a cell when its column is one RoleCrew read; tighten this if real replies trip it.
            bool clear = m.Groups["qs"].Success || m.Groups["ps"].Success || columns.Contains(m.Groups["col"].Value)
                || CellWord.IsMatch(text[Math.Max(0, m.Index - 24)..m.Index]) || joined && previousClear;
            if (clear) refs.Add((m, joined));
            previous = m;
            previousClear = clear;
        }

        bool csv = report.Format == "CSV";
        string sheetName = csv ? Path.GetFileNameWithoutExtension(report.FileName) : report.Sheet;
        var checks = new List<SalesCellCheck>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < refs.Count; i++)
        {
            var (m, joined) = refs[i];
            string cell = m.Groups["col"].Value + m.Groups["row"].Value, quoted = m.Value;
            string? sheet = m.Groups["ps"].Success ? m.Groups["ps"].Value : m.Groups["qs"].Success ? m.Groups["qs"].Value : null;
            string? book = m.Groups["bk"].Success ? m.Groups["bk"].Value[1..^1] : null;
            if (sheet != null && sheet.StartsWith('[') && sheet.IndexOf(']') is > 0 and var close) { book = sheet[1..close]; sheet = sheet[(close + 1)..]; }
            if (sheet != null && string.Equals(sheet, report.FileName, StringComparison.OrdinalIgnoreCase)) { book ??= sheet; sheet = null; }

            SalesCellCheck result;
            if (book != null && !string.Equals(Path.GetFileName(book), report.FileName, StringComparison.OrdinalIgnoreCase))
                result = new(quoted, SalesCheck.NotChecked, $"“{quoted}” names the file “{book}”, not {report.FileName}, so it was not checked.");
            else if (sheet != null && !string.Equals(sheet, sheetName, StringComparison.OrdinalIgnoreCase))
                result = new(quoted, SalesCheck.NotChecked, csv
                    ? $"“{quoted}” names the sheet “{sheet}”, but {report.FileName} is a CSV file without sheets, so it was not checked."
                    : $"“{quoted}” names the sheet “{sheet}”. This revision holds only the sheet {report.Sheet}, so it was not checked.");
            else if (!index.TryGetValue(cell, out var row))
                result = new(quoted, SalesCheck.NotChecked, $"“{quoted}” is not one of the cells RoleCrew read ({report.RegionHeader} in column {columns[0]}, {report.RevenueHeader} in column {columns[1]}), so it was not checked.");
            else
            {
                bool revenue = row.RevenueCell == cell;
                string role = !revenue ? $"the region label in row {row.Row}" : row.Region == region ? $"one of the {region} rows in this total" : $"a {row.Region} row, not part of the {region} total";
                string fact = $"{Where(report, cell)} = {(revenue ? row.RevenueText : $"“{row.Region}”")} ({role}).";
                int end = m.Index + m.Length, stop = Math.Min(i + 1 < refs.Count ? refs[i + 1].Ref.Index : text.Length, end + 120);
                // A reference joined to the one before it ("B4 and B5 = -32.15") shares that value, so it is not read as this cell's own.
                var claim = joined ? Match.Empty : Claim.Match(text[end..stop]);
                string? amount = claim.Success ? claim.Groups["amt"].Value : null;
                decimal? value = amount == null ? null : ClaimAmount(amount);
                result = amount == null ? new(quoted, SalesCheck.Found, fact + " The reply gives no value for it here.", cell)
                    : value == null ? new(quoted, SalesCheck.Found, fact + $" The amount written next to it, “{amount}”, is not clear enough to compare.", cell)
                    : revenue && value == row.Revenue ? new(quoted, SalesCheck.Matches, fact + $" The reply's value {amount} matches.", cell)
                    : new(quoted, SalesCheck.Differs, $"The reply says {cell} is {amount}, but {fact}", cell);
            }
            if (seen.Add(result.Note)) checks.Add(result);
        }
        return new(checks, partial);
    }

    /// <summary>1,017,338.00 or 1017338 or -$27.50. A comma is a decimal mark only before one or two digits (27,5); anything else ambiguous gives null.</summary>
    private static decimal? ClaimAmount(string text)
    {
        bool negative = text.Contains('-') || text.Contains('−');
        string s = text.Trim('-', '−', '$', '€', '£');
        if (s.Contains(','))
            s = Regex.IsMatch(s, @"^\d{1,3}(,\d{3})+(\.\d+)?$") ? s.Replace(",", "") : Regex.IsMatch(s, @"^\d+,\d{1,2}$") ? s.Replace(',', '.') : "";
        if (!decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d)) return null;
        return negative ? -d : d;
    }
}
