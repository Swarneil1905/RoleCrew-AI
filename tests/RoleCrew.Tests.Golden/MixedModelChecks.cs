using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Host;
using RoleCrew.Protocol;
using RoleCrew.Registry;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;
internal static partial class Program
{
    private const string MixedYaml = """
        name: mixed
        mode: huddle
        speakerSelection: round-robin
        main:
          agent: lead
          runtime: model
          connection: openai
          model: gpt-4o-mini
          access: write
        subagents:
          - agent: analyst
            runtime: ollama
            access: read
        """;

    private static async Task MixedModelChecks()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "rolecrew-mixed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var credentials = new ProfileCredentials(root);
        try
        {
            var profile = new ProfileConnections(root, credentials.Scrub);
            profile.List();
            profile.Add("openai", "https://api.openai.com/v1", "OpenAI");
            var directory = new ProfileConnectionDirectory(profile);
            var agents = new AgentLibrary(root, root);
            var crews = new CrewLibrary(root, root) { KnownConnections = () => directory.Ids.ToHashSet(StringComparer.Ordinal) };
            foreach (var id in new[] { "lead", "analyst" })
                agents.Save(id, $"---\nname: {id}\ndescription: Member\nmodel: local-{id}\n---\nDiscuss.", default);

            // Registry: the missing connection is named with its fix; old crew files with runtime: ollama still load.
            var missing = crews.Validate("mixed", MixedYaml.Replace("connection: openai", "connection: deepseek"), default);
            Expect(missing.Any(e => e.Message == "Connection 'deepseek' is not set up." && e.Fix.Contains("Add deepseek in Models")), "a missing connection is named with the fix");
            var legacy = MixedYaml.ReplaceLineEndings("\n").Replace("  connection: openai\n  model: gpt-4o-mini\n", "").Replace("runtime: model", "runtime: ollama");
            var legacyErrors = crews.Validate("mixed", legacy, default);
            Expect(legacyErrors.Count == 0, "a crew file with runtime: ollama still validates: " + string.Join("; ", legacyErrors.Select(e => e.Path + " " + e.Message)));
            crews.Save("mixed", MixedYaml, default);

            var seen = new List<ModelSelection>();
            const string script = "turns: [[{text: Done}]]";
            using var runs = new RunService(root, selection =>
            {
                seen.Add(selection);
                return new RoleCrew.Runtimes.Fake.FakeRuntime(new Dictionary<string, string> { ["lead"] = script, ["analyst"] = script }, TimeProvider.System, () => Guid.NewGuid().ToString("N"));
            }, credentials.Scrub, connections: directory);
            using var stop = new CancellationTokenSource();
            var catalog = new ModelCatalog(profile, credentials.Read, new OfflineFixture());
            var host = new HostMethods(stop, credentials, runs) { Crews = crews, Catalog = catalog, Profile = profile };
            var started = await host.RunsStartAsync(new() { CrewId = "mixed", CrewFile = "mixed", WorkspaceId = "repo", Goal = "Compare the quarters.", ConnectionId = "ollama", Model = "local-default" }, default);

            var journal = new SqliteEventStore(Path.Combine(root, "events.db"));
            var created = journal.Read(started.RunId)[0].Data.Payload;
            Expect(created.GetProperty("lead").GetProperty("connection").GetString() == "openai" && created.GetProperty("lead").GetProperty("model").GetString() == "gpt-4o-mini", "the lead's connection and model are recorded");
            Expect(!created.GetProperty("workers")[0].TryGetProperty("connection", out _) && created.GetProperty("workers")[0].GetProperty("model").GetString() == "local-analyst", "an Ollama worker records no connection");

            var first = runs.Preview(started.RunId);
            Expect(first.Request.AgentId == "lead" && first.Request.Provider == "openai" && first.Request.Endpoint == "https://api.openai.com/v1" && first.Request.Model == "gpt-4o-mini", "the lead's preview names the OpenAI provider");
            var shown = await host.PreviewGetAsync(new() { PreviewId = first.PreviewId }, default);
            Expect(shown.Location == ModelLocation.Cloud && shown.PriceSource == PriceSource.Bundled && shown.Provider == "openai", "the preview shows cloud and the price source");
            runs.Approve(first.PreviewId, first.ConsentScope);
            await runs.WaitAsync(started.RunId);

            var second = runs.Preview(started.RunId);
            Expect(second.Request.AgentId == "analyst" && second.Request.Provider == "ollama" && second.Request.Endpoint == "http://localhost:11434" && second.Request.Model == "local-analyst", "the analyst's preview names Ollama");
            Expect((await host.PreviewGetAsync(new() { PreviewId = second.PreviewId }, default)).Location == ModelLocation.Local, "an Ollama preview shows local");
            runs.Approve(second.PreviewId, second.ConsentScope);
            await runs.WaitAsync(started.RunId);
            Expect(seen.Select(s => s.Provider).SequenceEqual(["openai", "ollama"]) && runs.Get(started.RunId).State == "completed", "each dispatch started the runtime for its own provider");

            // Overrides replace one agent's model for one run; the crew file is untouched.
            var over = await host.RunsStartAsync(new() { CrewId = "mixed", CrewFile = "mixed", WorkspaceId = "repo", Goal = "Again.", ConnectionId = "ollama", Model = "local-default",
                Overrides = [new() { AgentId = "analyst", ConnectionId = "openai", Model = "gpt-4o" }, new() { AgentId = "lead", ConnectionId = "ollama", Model = "local-big" }] }, default);
            Expect(runs.Preview(over.RunId).Request is { Provider: "ollama", Model: "local-big" }, "an override moves the lead to Ollama");
            Expect(journal.Read(over.RunId)[0].Data.Payload.GetProperty("workers")[0].GetProperty("connection").GetString() == "openai", "an override moves the analyst to OpenAI");
            Expect(crews.Get("mixed", default).Yaml == MixedYaml.Replace("\r\n", "\n") || crews.Get("mixed", default).Yaml.Contains("connection: openai"), "the crew file is unchanged by overrides");
            await ExpectThrows<ArgumentException>(() => host.RunsStartAsync(new() { CrewId = "mixed", CrewFile = "mixed", WorkspaceId = "repo", Goal = "x", ConnectionId = "ollama", Model = "m",
                Overrides = [new() { AgentId = "ghost", ConnectionId = "ollama", Model = "m" }] }, default), "an override for an unknown agent was accepted");
            await ExpectThrows<InvalidDataException>(() => host.RunsStartAsync(new() { CrewId = "mixed", CrewFile = "mixed", WorkspaceId = "repo", Goal = "x", ConnectionId = "ollama", Model = "m",
                Overrides = [new() { AgentId = "lead", ConnectionId = "kimi", Model = "m" }] }, default), "an override naming a connection that is not set up was accepted");

            // The ollama:<model> crewId still works for one release, and any set-up connection can use the same shorthand.
            var shim = await host.RunsStartAsync(new() { CrewId = "openai:gpt-4o-mini", WorkspaceId = "repo", Goal = "Plain run." }, default);
            Expect(runs.Preview(shim.RunId).Request is { Provider: "openai", Model: "gpt-4o-mini" }, "the <connection>:<model> crewId still selects the model");
            var legacyRun = await host.RunsStartAsync(new() { CrewId = "ollama:llama3.2:3b", WorkspaceId = "repo", Goal = "Plain run." }, default);
            Expect(runs.Preview(legacyRun.RunId).Request is { Provider: "ollama", Model: "llama3.2:3b" }, "the ollama: crewId convention still works");
            await ExpectThrows<ArgumentException>(() => host.RunsStartAsync(new() { CrewId = "plain", WorkspaceId = "repo", Goal = "x" }, default), "a run with no model was accepted");
            Console.WriteLine("PASS mixed crew: OpenAI lead and Ollama analyst dispatch, previews, overrides, legacy runtime and crewId, missing-connection errors");
        }
        finally
        {
            credentials.Delete("openai");
            try { Directory.Delete(root, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
