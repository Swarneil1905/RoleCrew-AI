using RoleCrew.Domain;
using RoleCrew.Engine;
using RoleCrew.Host;
using RoleCrew.Protocol;
using RoleCrew.Registry;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;
internal static partial class Program
{
    private const string CrewYaml = "name: sales\nmode: delegation\nmain:\n  agent: lead\n  access: write\nsubagents:\n  - agent: analyst\n    access: read\n  - agent: coder\n    access: write\n    worktree: second\n";

    private static async Task EditedBudgetChecks(string root, CrewLibrary crews, CrewFile source)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "edited-budget")).FullName;
        const string script = "turns: [[{text: Done}, {usage: {tokensIn: 1200, tokensOut: 200, usd: 0}}]]";
        using var runs = new RunService(folder, _ => new RoleCrew.Runtimes.Fake.FakeRuntime(
            new Dictionary<string, string> { ["lead"] = script }, TimeProvider.System, () => Guid.NewGuid().ToString("N")));
        var first = runs.Start("ollama:local", "workspace", "First", 9000, 0, crews, "sales");
        var firstPreview = runs.Preview(first.RunId);
        if (firstPreview.Request.RunBudget.MaxTokens != 9000 || firstPreview.Request.CrewBudget.MaxTokens != 12000)
            throw new Exception("A per-run override changed the crew budget.");
        runs.Approve(firstPreview.PreviewId, firstPreview.ConsentScope);
        await runs.WaitAsync(first.RunId);
        var pending = runs.Start("ollama:local", "workspace", "Pending", 10000, 0, crews, "sales");
        var previous = runs.Preview(pending.RunId);
        var tightened = previous.EstTokensIn + previous.EstTokensOut + 500;
        if (tightened > previous.Request.RunBudget.MaxTokens) throw new Exception("Budget fixture cannot satisfy the immutable run limit.");
        crews.Save("sales", source.Yaml.Replace("12000", tightened.ToString(System.Globalization.CultureInfo.InvariantCulture)), default);
        runs.Approve(previous.PreviewId, previous.ConsentScope);
        await runs.WaitAsync(pending.RunId).WaitAsync(Patience);
        if (runs.Get(pending.RunId).State != "completed")
            throw new Exception("The lowered cap charged this run for the first run's 1,400 tokens.");
        crews.Save("sales", source.Yaml.Replace("12000", "18000"), default);
        var next = runs.Start("ollama:local", "workspace", "Second", null, 0, crews, "sales");
        var preview = runs.Preview(next.RunId);
        if (preview.Request.CrewBudget.MaxTokens != 18000 || runs.Preview(pending.RunId).Request.RunBudget.MaxTokens != 10000)
            throw new Exception("Editing the crew cap rewrote a pending run budget.");
        runs.Approve(preview.PreviewId, preview.ConsentScope);
        await runs.WaitAsync(next.RunId);
        if (runs.Get(next.RunId).State != "completed") throw new Exception("Revised crew budget blocked dispatch.");
        crews.Save("sales", CrewYaml, default);
        var normal = runs.Start("ollama:local", "workspace", "No override", 9000, 0, crews, "sales");
        var restored = runs.Preview(normal.RunId);
        if (restored.Request.CrewBudget.MaxTokens != 16000 || restored.Request.RunBudget.MaxTokens != 9000)
            throw new Exception("Clearing the crew override allowed a per-run cap to pin the crew below its default.");
        runs.Approve(restored.PreviewId, restored.ConsentScope);
        await runs.WaitAsync(normal.RunId);
        crews.Save("sales", source.Yaml, default);
    }

    private static async Task CrewLibraryChecks()
    {
        var root = Path.Combine(Path.GetTempPath(), "rolecrew-crews-" + Guid.NewGuid().ToString("N"));
        var home = Path.Combine(root, "user"); var repo = Path.Combine(root, "repo");
        Directory.CreateDirectory(home); Directory.CreateDirectory(repo);
        try
        {
            using var stop = new CancellationTokenSource();
            using var runs = new RunService(root, _ => throw new Exception("Crew library launched a runtime"));
            var host = new HostMethods(stop, new ProfileCredentials(root), runs) { Agents = new AgentLibrary(home, repo), Crews = new CrewLibrary(home, repo) };
            await DebateCompletion();
            const string presetId = "analyst-debate";
            var template = await host.CrewsGetAsync(new() { CrewId = presetId }, default);
            var debate = host.Crews.Load(presetId, "local-test", default);
            foreach (var id in new[] { "bug-fix", "writer-critic", "analyst-debate" })
                if (host.Crews.TokenLimit(id) != 64000) throw new Exception($"Unexpected default budget for {id}.");
            if (debate.SpeakerSelection != "round-robin" ||
                !debate.Workers.Prepend(debate.Lead).Select(m => m.AgentId).SequenceEqual(["debate-analyst", "debate-skeptic", "debate-editor"]) ||
                debate.Workers.Prepend(debate.Lead).Any(m => m.Model != "local-test" || string.IsNullOrWhiteSpace(m.Instructions)))
                throw new Exception("Debate preset must launch all three bounded roles from an empty profile.");
            var custom = template.Yaml.Replace("64000", "22000");
            host.Crews.Save(presetId, custom, default, false, template.Yaml);
            if (new CrewLibrary(home, repo).Get(presetId, default).Yaml != custom ||
                new CrewLibrary(repo, repo).Get(presetId, default).Yaml != template.Yaml)
                throw new Exception("Editing the preset must save a user copy and preserve the shipped template.");
            File.Delete(Path.Combine(home, ".rolecrew", "crews", presetId + ".yaml"));
            Directory.Delete(Path.Combine(home, ".rolecrew", "crews"));
            foreach (var name in new[] { "lead", "analyst", "coder" })
                await host.AgentsSaveAsync(new AgentFile { AgentId = name, Markdown = $"---\nname: {name}\ndescription: {name} role\n---\nWork.\n" }, default);
            var file = new CrewFile { CrewId = "sales", Yaml = CrewYaml };
            var edited = file with { Yaml = CrewYaml.Replace("mode: delegation", "mode: delegation\nmaxTokens: 12000")
                .Replace("agent: lead", "agent: lead\n  runtime: ollama\n  instructions: Check the totals.") };
            var rehearsal = await host.CrewsTestAsync(edited, default);
            if (!rehearsal.Agents.SequenceEqual(["lead", "analyst", "coder"]) || Directory.Exists(Path.Combine(home, ".rolecrew", "crews")) || runs.List().Count != 0)
                throw new Exception("Testing an unsaved crew must exercise every fake participant without persisting anything.");
            try { await host.CrewsTestAsync(edited with { Yaml = edited.Yaml.Replace("agent: coder", "agent: lead") }, default); throw new Exception("Invalid rehearsal started"); }
            catch (ArgumentException) { }
            await host.CrewsSaveAsync(edited, default);
            try { await host.CrewsSaveAsync(file with { CreateOnly = true }, default); throw new Exception("Overwrote an existing crew."); } catch (LibraryConflictException) { }
            try { await host.CrewsSaveAsync(file with { ExpectedYaml = CrewYaml }, default); throw new Exception("Overwrote a concurrent edit."); } catch (LibraryConflictException) { }
            try { await host.AgentsSaveAsync(new AgentFile { AgentId = "lead", Markdown = "---\nname: lead\ndescription: replacement\n---\n", CreateOnly = true }, default); throw new Exception("Replaced library agent."); } catch (LibraryConflictException) { }
            var launch = host.Crews.Load("sales", "local", default);
            if (launch.MaxTokens != 12000 || launch.Lead.Instructions != "Check the totals.") throw new Exception("Crew inspector settings lost.");
            var configured = runs.Start("ollama:local", "workspace", "Review orders", 12000, 0, host.Crews, "sales");
            try { runs.Start("ollama:local", "workspace", "Review orders", 16000, 0, host.Crews, "sales"); throw new Exception("A budget above the crew limit was quietly lowered."); }
            catch (ArgumentException error) when (error.Message.Contains("limits a run to 12000 tokens")) { }
            var prepared = runs.Preview(configured.RunId).Request;
            if (prepared.RunBudget.MaxTokens != 12000 || prepared.Packet != "Check the totals.\n\nReview orders") throw new Exception("Crew limits or instructions omitted from preview.");

            if ((await host.CrewsValidateAsync(file, default)).Errors.Count != 0) throw new Exception("Valid crew rejected");
            await EditedBudgetChecks(root, host.Crews, edited);
            // One writer plus readers in a single worktree is valid; so is a crew with one writer in each of two worktrees (CrewYaml).
            if ((await host.CrewsValidateAsync(file with { Yaml = CrewYaml.Replace("    access: write\n    worktree: second\n", "    access: read\n") }, default)).Errors.Count != 0) throw new Exception("One writer plus readers rejected");
            var parsed = CrewRegistry.Parse(CrewYaml, out var parseErrors);
            if (parseErrors.Count != 0 || parsed is not { Mode: "delegation", Autonomy: AutonomyLevel.ApproveKeySteps } || parsed.Main.AgentId != "lead" ||
                parsed.Subagents.Count != 2 || parsed.Main.Worktree != "main") throw new Exception("Crew parse or defaults wrong");
            foreach (var (text, level) in new[] { ("watch-only", AutonomyLevel.WatchOnly), ("approve-key-steps", AutonomyLevel.ApproveKeySteps), ("approve-everything", AutonomyLevel.ApproveEverything) })
                if (CrewRegistry.Parse(CrewYaml.Replace("mode:", "autonomy: " + text + "\nmode:"), out _)?.Autonomy != level) throw new Exception("Autonomy " + text);
            if (CrewRegistry.Parse(CrewYaml.Replace("delegation", "huddle"), out _)?.Mode != "huddle") throw new Exception("Huddle mode");
            var configuredHuddle = CrewYaml.Replace("delegation", "huddle\nspeakerSelection: model-selected\nmaxTokens: 12000");
            if (CrewRegistry.Parse(configuredHuddle, out _) is not { SpeakerSelection: "model-selected", MaxTokens: 12000 })
                throw new Exception("Crew setup lost the huddle strategy or budget.");
            // Each case must produce a diagnostic with a path and a fix.
            foreach (var bad in new[] {
                CrewYaml.Replace("delegation", "swarm"),
                CrewYaml.Replace("mode:", "maxTokens: -1\nmode:"),
                CrewYaml.Replace("agent: lead", "agent: lead\n  runtime: typo"),
                CrewYaml.Replace("mode:", "autonomy: whenever\nmode:"),
                CrewYaml.Replace("name: sales\n", ""),
                CrewYaml.Replace("subagents:\n", "extra: 1\nsubagents:\n"),
                CrewYaml.Replace("    access: read\n", "    access: read\n  - agent: lead\n"),
                CrewYaml.Replace("    worktree: second\n", ""),            // two writers in one worktree
                CrewYaml.Replace("agent: analyst", "agent: ghost"),          // unknown agent
                CrewYaml.Replace("  access: write\nsubagents", "  access: read\nsubagents"),   // worktree main has only readers
                CrewYaml.Replace("  access: write\nsubagents", "  access: read\nsubagents").Replace("access: write", "access: read"), // no writer at all
                CrewYaml.Replace("    worktree: second\n", "    worktree: |\n      main\n"),   // block scalar "main\n" must not dodge the writer rule
                CrewYaml.Replace("name: sales", "name: |\n  sales"),          // trailing newline in name
                CrewYaml.Replace("name: sales", "name: other"),              // name must equal crewId
                CrewYaml.Replace("name: sales", "name: &a sales\nalias: *a") })
            {
                var issues = (await host.CrewsValidateAsync(file with { Yaml = bad }, default)).Errors;
                if (issues.Count == 0 || issues.Any(x => string.IsNullOrWhiteSpace(x.Path) || string.IsNullOrWhiteSpace(x.Fix))) throw new Exception("Expected crew diagnostics for:\n" + bad);
                try { await host.CrewsSaveAsync(file with { Yaml = bad }, default); throw new Exception("Saved invalid crew"); } catch (ArgumentException) { }
            }
            if ((await host.CrewsValidateAsync(file with { CrewId = "sales\n" }, default)).Errors.Count == 0) throw new Exception("Crew id with trailing newline accepted");
            // Writer-rule diagnostics must name the worktree.
            foreach (var yaml in new[] { CrewYaml.Replace("  access: write\nsubagents", "  access: read\nsubagents"), CrewYaml.Replace("    worktree: second\n", "") })
                if (!(await host.CrewsValidateAsync(file with { Yaml = yaml }, default)).Errors.Any(x => x.Message.Contains("'main'"))) throw new Exception("Diagnostic does not name the worktree");
            if ((await host.CrewsValidateAsync(file with { CrewId = "../sales" }, default)).Errors.Count == 0) throw new Exception("Invalid crew id accepted");
            if ((await host.CrewsValidateAsync(file with { Yaml = new string('x', 256 * 1024 + 1) }, default)).Errors.Count == 0) throw new Exception("Oversized crew accepted");
            await host.CrewsSaveAsync(file, default);
            if ((await host.CrewsGetAsync(new() { CrewId = "sales" }, default)).Yaml != CrewYaml) throw new Exception("Crew save/get changed YAML");
            var projectCrews = Directory.CreateDirectory(Path.Combine(repo, ".rolecrew", "crews")).FullName;
            File.WriteAllText(Path.Combine(projectCrews, "sales.yaml"), CrewYaml.Replace("coder", "lead2"));
            if (!(await host.CrewsGetAsync(new() { CrewId = "sales" }, default)).Yaml.Contains("lead2")) throw new Exception("Project crew must override user crew");
            var listed = (await host.CrewsListAsync(new(), default)).Crews;
            if (!listed.Select(x => x.CrewId).SequenceEqual(["analyst-debate", "bug-fix", "sales", "writer-critic"])) throw new Exception("Crew list mismatch");
            // A saved crew is edited in its project file, never duplicated into the user folder.
            await host.CrewsSaveAsync(file, default);
            if (File.ReadAllText(Path.Combine(projectCrews, "sales.yaml")) != CrewYaml) throw new Exception("Existing project crew not replaced in place");
            try { await host.CrewsGetAsync(new() { CrewId = "missing" }, default); throw new Exception("Missing crew found"); } catch (KeyNotFoundException) { }
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            try { await host.CrewsSaveAsync(file, cancelled.Token); throw new Exception("Cancelled save succeeded"); } catch (OperationCanceledException) { }
            if (Directory.EnumerateFiles(root, "*.tmp", SearchOption.AllDirectories).Any()) throw new Exception("Temporary crew files leaked");
            var full = Directory.CreateDirectory(Path.Combine(root, "full", ".rolecrew", "crews"));
            for (var i = 0; i < 1024; i++) File.WriteAllText(Path.Combine(full.FullName, $"crew-{i}.yaml"), CrewYaml);
            var atLimit = new CrewRegistry(Path.Combine(root, "full"), Path.Combine(root, "empty-project"));
            if (atLimit.List(default).Count != 1027) throw new Exception("A shipped preset consumed the owner library quota.");
            Console.WriteLine("PASS crew definition parse, autonomy default, one-writer-per-worktree validation and crews RPCs");
        }
        finally { Directory.Delete(root, true); }
    }
}
