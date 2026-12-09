using RoleCrew.Domain;
using RoleCrew.Registry;

namespace RoleCrew.Tests.Golden;
internal static partial class Program
{
    private const string InspectorCrew = "name: sales\nmode: delegation\nmaxTokens: 12000\nbudgetUsd: 5\nchecks:\n  - dotnet test\n  - npm run lint\nmain:\n  agent: lead\n  access: write\n"
        + "  budgetUsd: 3\n  budgetTokens: 8000\n  maxTurns: 20\n  askBefore: approve-everything\nsubagents:\n  - agent: reviewer\n    access: read\n";

    // Each new field is saved and parsed, and each rule names the field and the fix with a path that points at that field.
    private static void CrewInspectorChecks()
    {
        var root = Directory.CreateTempSubdirectory("rolecrew-inspector-").FullName;
        try
        {
            var registry = new CrewRegistry(root, root);
            IReadOnlyList<AgentDiagnostic> Check(string yaml) => registry.Validate("sales", yaml);
            if (Check(InspectorCrew).Count != 0) throw new Exception("Valid inspector fields rejected: " + string.Join("; ", Check(InspectorCrew).Select(x => x.Message)));
            var crew = CrewRegistry.Parse(InspectorCrew, out _) ?? throw new Exception("Inspector crew did not parse");
            if (crew is not { BudgetUsd: 5, MaxTokens: 12000 } || !crew.Checks.SequenceEqual(["dotnet test", "npm run lint"])
                || crew.Main is not { BudgetUsd: 3, BudgetTokens: 8000, MaxTurns: 20, AskBefore: AutonomyLevel.ApproveEverything })
                throw new Exception("Inspector fields were lost on parse.");

            void Expect(string yaml, string path, string message, string fix)
            {
                var issue = Check(yaml).FirstOrDefault(x => x.Path == path) ?? throw new Exception("No diagnostic at " + path + " for:\n" + yaml);
                if (!issue.Message.Contains(message) || !issue.Fix.Contains(fix)) throw new Exception($"Diagnostic at {path} was '{issue.Message}' / '{issue.Fix}'");
            }
            Expect(InspectorCrew.Replace("  access: read\n", "  access: write\n"), "/subagents/0/access",
                "Two agents can write worktree 'main': lead, reviewer.", "Set reviewer to Read only");
            Expect(InspectorCrew.Replace("  access: write\n", "  access: read\n"), "/main/access", "Worktree 'main' has no writer.", "Set lead to Write");
            // Runs do not enforce per-member budgets and the editor no longer shows them, so they never block a crew it cannot fix.
            if (Check(InspectorCrew.Replace("budgetUsd: 3", "budgetUsd: 9").Replace("budgetTokens: 8000", "budgetTokens: 50000"))
                    .Any(x => x.Path is "/main/budgetUsd" or "/main/budgetTokens"))
                throw new Exception("A member budget the editor does not show blocked the crew.");
            Expect(InspectorCrew.Replace("agent: lead\n", "agent: lead\n  runtime: model\n"), "/main/model", "'lead' uses a cloud model but no model is chosen.", "Choose a model");
            Expect(InspectorCrew.Replace("agent: lead\n", "agent: lead\n  runtime: codex\n  model: x\n"), "/main/runtime", "names a connection or model but uses codex", "runtime: model");
            // Out-of-range or wrong-typed values fail the schema with a path and a fix.
            foreach (var bad in new[] { InspectorCrew.Replace("maxTurns: 20", "maxTurns: 0"), InspectorCrew.Replace("maxTurns: 20", "maxTurns: 201"),
                InspectorCrew.Replace("budgetUsd: 3", "budgetUsd: -1"), InspectorCrew.Replace("askBefore: approve-everything", "askBefore: sometimes"),
                InspectorCrew.Replace("  - dotnet test\n", "  - \"\"\n"), InspectorCrew.Replace("budgetTokens: 8000", "budgetTokens: 1.5") })
                if (Check(bad) is not { Count: > 0 } found || found.Any(x => string.IsNullOrWhiteSpace(x.Path) || string.IsNullOrWhiteSpace(x.Fix)))
                    throw new Exception("Expected a diagnostic for:\n" + bad);
            // A crew may carry a one-line description for its card; a long one fails with a path.
            if (Check(InspectorCrew.Replace("mode: delegation\n", "mode: delegation\ndescription: Lead writes, Reviewer checks.\n")).Count != 0)
                throw new Exception("A crew description was rejected.");
            if (Check(InspectorCrew.Replace("mode: delegation\n", "mode: delegation\ndescription: " + new string('x', 161) + "\n")) is not { Count: > 0 })
                throw new Exception("A crew description over 160 characters was accepted.");
            Console.WriteLine("PASS crew inspector fields parse, and each validation rule names its field and fix");
        }
        finally { Directory.Delete(root, true); }
    }
}
