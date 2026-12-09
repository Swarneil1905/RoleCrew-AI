using RoleCrew.Engine;
using RoleCrew.Host;
using RoleCrew.Protocol;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;
internal static partial class Program
{
    private static async Task AgentLibraryChecks()
    {
        var root = Path.Combine(Path.GetTempPath(), "rolecrew-agents-" + Guid.NewGuid().ToString("N"));
        var home = Path.Combine(root, "user"); var repo = Path.Combine(root, "repo");
        Directory.CreateDirectory(home); Directory.CreateDirectory(repo);
        try
        {
            using var stop = new CancellationTokenSource();
            using var runs = new RunService(root, _ => throw new Exception("Registry launched a runtime"));
            var host = new HostMethods(stop, new ProfileCredentials(root), runs) { Agents = new AgentLibrary(home, repo) };
            var id = new AgentKey { AgentId = "analyst" };
            var file = new AgentFile { AgentId = id.AgentId, Markdown = "---\nname: analyst\ndescription: Check sales\n---\nTrace a refund to its row.\n" };
            await host.AgentsSaveAsync(file, default);
            if ((await host.AgentsGetAsync(id, default)).Markdown != file.Markdown) throw new Exception("Save/load changed Markdown");
            var projectAgents = Directory.CreateDirectory(Path.Combine(repo, ".rolecrew", "agents")).FullName;
            File.WriteAllText(Path.Combine(projectAgents, "analyst.md"), file.Markdown.Replace("Check sales", "Check project sales"));
            var imports = Directory.CreateDirectory(Path.Combine(repo, ".claude", "agents")).FullName;
            const string imported = "---\r\nname: reviewer\r\ndescription: |\r\n  Review the sales numbers.\r\ntools: Read, Grep\r\nmodel: sonnet\r\n---\r\nReview the evidence.\r\n";
            File.WriteAllText(Path.Combine(imports, "old-filename.md"), imported);
            var agents = (await host.AgentsListAsync(new(), default)).Agents;
            if (agents.Count != 9 || !agents.Single(x => x.AgentId == "analyst").Markdown.Contains("Check project sales") ||
                agents.Single(x => x.AgentId == "reviewer").Markdown != imported) throw new Exception("Import or precedence mismatch");
            var catalogModels = (await host.CrewsCatalogAsync(new(), default)).AgentModels;
            if (catalogModels.Count != agents.Count || catalogModels.Single(x => x.AgentId == "reviewer").Model != "sonnet" ||
                catalogModels.Single(x => x.AgentId == "analyst").Model != null) throw new Exception("Catalog did not carry each agent's model line");
            foreach (var bad in new[] { "description: test", "name: analyst\ndescription: [wrong]", "name: analyst\nname: other\ndescription: value" })
            {
                var invalid = file with { Markdown = "---\n" + bad + "\n---\nInstructions." };
                var issues = (await host.AgentsValidateAsync(invalid, default)).Errors;
                if (issues.Count == 0 || issues.Any(x => string.IsNullOrWhiteSpace(x.Path) || string.IsNullOrWhiteSpace(x.Fix))) throw new Exception("Expected field diagnostics");
                try { await host.AgentsSaveAsync(invalid, default); throw new Exception("Saved invalid definition"); } catch (ArgumentException) { }
            }
            var newline = new AgentFile { AgentId = "foo\n", Markdown = "---\nname: |\n  foo\ndescription: value\n---\nText" };
            if ((await host.AgentsValidateAsync(newline, default)).Errors.Count == 0) throw new Exception("Agent id and name with trailing newline accepted");
            var traversal = file with { AgentId = "../analyst" };
            if ((await host.AgentsValidateAsync(traversal, default)).Errors.Count == 0) throw new Exception("Invalid file identifier accepted");
            File.WriteAllText(Path.Combine(projectAgents, "broken.md"), "---\nname: [\n---\nRepair me");
            if ((await host.AgentsGetAsync(id, default)).AgentId != id.AgentId) throw new Exception("Malformed sibling blocked valid agent");
            var broken = await host.AgentsGetAsync(new() { AgentId = "broken" }, default);
            if ((await host.AgentsValidateAsync(broken, default)).Errors.Count == 0) throw new Exception("Malformed sibling lost diagnostics");
            File.Delete(Path.Combine(projectAgents, "broken.md"));
            var userImports = Directory.CreateDirectory(Path.Combine(home, ".claude", "agents")).FullName;
            File.WriteAllText(Path.Combine(userImports, "personal-file.md"), imported.Replace("reviewer", "personal"));
            var listed = (await host.AgentsListAsync(new(), default)).Agents;
            if (listed.Count != agents.Count + 1) throw new Exception("User Claude agents not loaded");
            // The Agents view shows where each winning file lives.
            if (listed.Single(x => x.AgentId == "personal").Scope != "user" || listed.Single(x => x.AgentId == "reviewer").Scope != "repo" ||
                listed.Any(x => x.Scope is not ("builtin" or "user" or "repo")) || (await host.AgentsGetAsync(new() { AgentId = "personal" }, default)).Scope != "user")
                throw new Exception("Agent scope is missing or wrong.");
            var editedImport = new AgentFile { AgentId = "reviewer", Markdown = imported + "\nKeep evidence.\n" };
            await host.AgentsSaveAsync(editedImport, default);
            if (File.ReadAllText(Path.Combine(imports, "old-filename.md")) != imported ||
                (await host.AgentsGetAsync(new() { AgentId = "reviewer" }, default)).Markdown != editedImport.Markdown)
                throw new Exception("Import save changed source or failed to override");
            foreach (var bad in new[] {
                "name: analyst\ndescription: value\ntools: 42",
                "name: analyst\ndescription: value\nmaxTurns: -1",
                "name: analyst\ndescription: &a [*a]",
                "name: analyst\ndescription: value\nmeta: " + new string('[', 40) + new string(']', 40) })
            {
                var issues = (await host.AgentsValidateAsync(file with { Markdown = "---\n" + bad + "\n---\nText" }, default)).Errors;
                if (issues.Count == 0) throw new Exception("Unsafe or schema-invalid YAML accepted");
            }
            if ((await host.AgentsValidateAsync(file with { Markdown = new string('x', 256 * 1024 + 1) }, default)).Errors.Count == 0)
                throw new Exception("Oversized agent accepted");
            var bom = file with { AgentId = "bom", Markdown = "\uFEFF" + file.Markdown.Replace("analyst", "bom") + "\n" };
            await host.AgentsSaveAsync(bom, default);
            if ((await host.AgentsGetAsync(new() { AgentId = "bom" }, default)).Markdown != bom.Markdown) throw new Exception("BOM or trailing newline lost");
            var native = Directory.CreateDirectory(Path.Combine(home, ".rolecrew", "agents")).FullName;
            var collisionFile = Path.Combine(native, "collision.md");
            var original = file.Markdown.Replace("analyst", "original");
            File.WriteAllText(collisionFile, original);
            var collision = file with { AgentId = "collision", Markdown = file.Markdown.Replace("analyst", "collision") };
            await host.AgentsSaveAsync(collision, default);
            if (File.ReadAllText(collisionFile) != original || (await host.AgentsGetAsync(new() { AgentId = "collision" }, default)).Markdown != collision.Markdown)
                throw new Exception("New definition overwrote unrelated filename collision");
            File.WriteAllText(Path.Combine(projectAgents, "import-collision.md"), original.Replace("original", "other"));
            File.WriteAllText(Path.Combine(imports, "import-collision.md"), imported.Replace("reviewer", "import-collision"));
            var importCollision = new AgentFile { AgentId = "import-collision", Markdown = imported.Replace("reviewer", "import-collision") + "Edit" };
            await host.AgentsSaveAsync(importCollision, default);
            if (File.ReadAllText(Path.Combine(projectAgents, "import-collision.md")) != original.Replace("original", "other") ||
                (await host.AgentsGetAsync(new() { AgentId = "import-collision" }, default)).Markdown != importCollision.Markdown)
                throw new Exception("Import override overwrote unrelated filename collision");
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            try { await host.AgentsSaveAsync(file, cancelled.Token); throw new Exception("Cancelled save succeeded"); }
            catch (OperationCanceledException) { }
            if (Directory.EnumerateFiles(root, "*.tmp", SearchOption.AllDirectories).Any()) throw new Exception("Temporary save files leaked");
            Console.WriteLine("PASS registry RPC save, validation, repository precedence and Claude import");
        }
        finally { Directory.Delete(root, true); }
    }
}
