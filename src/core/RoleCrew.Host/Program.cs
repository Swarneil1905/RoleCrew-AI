using System.Runtime.CompilerServices;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Host;
using RoleCrew.Protocol;
using RoleCrew.Runtimes;
using RoleCrew.Runtimes.Model;

if (args is ["--crew-mcp"]) return await RoleCrew.McpShim.StdioRelay.RunAsync();
if (args is ["--check-crew-mcp"]) return await CrewMcpCheck.RunAsync();
#if ROLECREW_DEV_FIXTURES
string? fixture = args is ["--fixture", "analyst-debate-done" or "bug-fix-waiting" or "empty-profile" or "showcase" or "mockup-v02" or "mockup-v03"] ? args[1] : null;
if (args.Length != 0 && fixture == null) return 64;
#else
if (args.Length != 0) return 64;
#endif

// Launch secrets travel only on inherited stdin, never command line or stdout.
using var stop = new CancellationTokenSource();
try
{
    var line = await Console.In.ReadLineAsync() ?? throw new ArgumentException("Missing bootstrap.");
    if (line.Length > 16384) throw new ArgumentException("Invalid bootstrap.");
    var bootstrap = JsonSerializer.Deserialize<Bootstrap>(line) ?? throw new ArgumentException("Invalid bootstrap.");
    if (string.IsNullOrWhiteSpace(bootstrap.pipeName) || bootstrap.pipeName.Length > 200 ||
        bootstrap.pipeName.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-') ||
        string.IsNullOrWhiteSpace(bootstrap.launchToken) || bootstrap.launchToken.Length < 32 ||
        !Path.IsPathFullyQualified(bootstrap.profilePath)) throw new ArgumentException("Invalid bootstrap.");
#if ROLECREW_DEV_FIXTURES
    if (fixture != null) UiFixture.RequireTemporaryProfile(bootstrap.profilePath);
#endif
    Directory.CreateDirectory(bootstrap.profilePath);
    using var ownership = new FileStream(Path.Combine(bootstrap.profilePath, "core.lock"),
        FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    var credentials = new ProfileCredentials(bootstrap.profilePath);
    TimeProvider clock = TimeProvider.System;
    Func<string>? nextId = null;
#if ROLECREW_DEV_FIXTURES
    var timeline = fixture == null ? null : new UiFixture.Timeline(bootstrap.profilePath);
    if (timeline != null) { clock = timeline; nextId = timeline.NextId; }
#endif
    var journal = new CommittedEvents(bootstrap.profilePath, credentials.Scrub, clock, nextId);
    journal.RecoverAfterTakingOwnership();
    async IAsyncEnumerable<WireEvent> Read(string run, long after, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var json in journal.ReadAsync(run, after, ct))
            yield return json.Deserialize<WireEvent>(ProtocolWire.Options)!;
    }
    var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    var repo = Environment.CurrentDirectory;
#if ROLECREW_DEV_FIXTURES
    if (fixture != null) repo = user = bootstrap.profilePath;
#endif
    var profile = new ProfileConnections(bootstrap.profilePath, credentials.Scrub, clock, nextId);
    var directory = new ProfileConnectionDirectory(profile);
    var crews = new CrewLibrary(user, repo) { KnownConnections = () => directory.Ids.ToHashSet(StringComparer.Ordinal) };
    var agents = new AgentLibrary(user, repo);
    HttpMessageHandler? provider = null;
#if ROLECREW_DEV_FIXTURES
    if (fixture == "mockup-v03") provider = new UiFixture.V03Provider();
#endif
    var catalog = new ModelCatalog(profile, credentials.Read, provider);
    Func<ModelSelection, IAgentRuntime> runtimeFactory = selection => ModelRuntime.ForProfile(
        new(selection.Provider, selection.Model, selection.Endpoint, selection.MaxOutputTokens,
            DisableThinking: selection.Provider == "ollama" && catalog.DisableThinking(selection.Endpoint, selection.Model)),
        bootstrap.profilePath, selection.Provider);
#if ROLECREW_DEV_FIXTURES
    if (fixture != null)
    {
        var scripted = UiFixture.Runtime(timeline!, fixture);
        var replies = new UiFixture.ReplyProvider();
        runtimeFactory = selection => (fixture, selection.Model) switch
        {
            ("mockup-v03", "marker-check") => UiFixture.Runtime(timeline!, "marker-check"),
            ("mockup-v03", "reply-check") => new ModelRuntime(new("ollama", selection.Model), _ => throw new InvalidOperationException(), replies),
            ("mockup-v03", "line-check") => new ModelRuntime(new("ollama", selection.Model), _ => throw new InvalidOperationException(), new UiFixture.LineEditProvider()),
            _ => scripted
        };
    }
#endif
    using var runs = new RunService(bootstrap.profilePath, runtimeFactory, credentials.Scrub, crewLibrary: crews, clock: clock, nextId: nextId, connections: directory)
        { ConfirmLocalModel = catalog.ConfirmLocal };
#if ROLECREW_DEV_FIXTURES
    if (fixture != null) await UiFixture.SeedAsync(fixture, runs, crews, profile, bootstrap.profilePath, timeline);
#endif
    var crewServing = runs.ServeCrewTools(CrewMcpCheck.LocalEndpoint(), stop.Token);
    var server = new PipeRpcServer(bootstrap.pipeName, bootstrap.launchToken,
        new HostMethods(stop, credentials, runs) { Crews = crews, Agents = agents,
#if ROLECREW_DEV_FIXTURES
            FixtureChecks = fixture == "mockup-v03" ? UiFixture.V03Checks() : null,
#endif
            Connections = new ConnectionService(profile, credentials, provider, catalog), Profile = profile, Catalog = catalog,
            Ollama = new OllamaService(profile, catalog, provider) }, Read, journal.LastSequence, new CoreLog(bootstrap.profilePath, credentials.Scrub));
    var serving = server.RunAsync(stop.Token, () => Console.WriteLine("READY"));
    var eof = Task.Run(async () => { while (await Console.In.ReadLineAsync() != null) { } await stop.CancelAsync(); });
    try { await await Task.WhenAny(serving, crewServing); }
    finally
    {
        await stop.CancelAsync();
        try { await Task.WhenAll(serving, crewServing); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        journal.PauseForShutdown();
    }
    return 0;
}
catch (OperationCanceledException) when (stop.IsCancellationRequested) { return 0; }
#if ROLECREW_DEV_FIXTURES
catch (Exception error)
{
    Console.Error.WriteLine("Core startup or transport failed.");
    if (fixture != null) Console.Error.WriteLine(error); // fixture builds only: say why seeding failed
    return 1;
}
#else
catch { Console.Error.WriteLine("Core startup or transport failed."); return 1; }
#endif

internal sealed record Bootstrap(string pipeName, string launchToken, string profilePath);
