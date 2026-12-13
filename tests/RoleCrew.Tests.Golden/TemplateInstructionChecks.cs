namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    // QA-04: built-in agents work on the chosen workspace with the workspace tools. Instructions written for pasted
    // code ("the supplied faulty code", "return the patch in the conversation") left agents asking the owner for files.
    private static Task TemplateInstructionChecks()
    {
        var templates = Path.Combine(AppContext.BaseDirectory, "Templates");
        var texts = new List<(string Where, string Text)>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(templates, "agents"), "*.md"))
            texts.Add((Path.GetFileName(file), File.ReadAllText(file).Split("---").Last().Trim()));
        foreach (var file in Directory.EnumerateFiles(Path.Combine(templates, "crews"), "*.yaml"))
            foreach (var line in File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.StartsWith("instructions: ", StringComparison.Ordinal)))
                texts.Add((Path.GetFileName(file), line["instructions: ".Length..]));
        if (texts.Count < 14) throw new Exception($"Expected 7 agent files and 7 crew instructions, found {texts.Count}.");
        foreach (var (where, text) in texts)
        {
            foreach (var stale in new[] { "supplied", "in the conversation" })
                if (text.Contains(stale, StringComparison.OrdinalIgnoreCase))
                    throw new Exception($"{where} still says '{stale}': agents read the workspace, nothing is pasted in.");
            if (!text.Contains("read_file", StringComparison.Ordinal))
                throw new Exception($"{where} does not tell the agent to read the workspace with read_file.");
        }
        foreach (var writer in new[] { "patch-author", "draft-writer" })
            if (!File.ReadAllText(Path.Combine(templates, "agents", writer + ".md")).Contains("propose_write", StringComparison.Ordinal))
                throw new Exception($"{writer} must propose its change with propose_write.");
        return Task.CompletedTask;
    }
}
