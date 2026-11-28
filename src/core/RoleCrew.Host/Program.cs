using System.Runtime.CompilerServices;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Host;
using RoleCrew.Protocol;
using RoleCrew.Runtimes;
using RoleCrew.Runtimes.Codex;
using RoleCrew.Runtimes.Model;

if (args is ["--crew-mcp"]) return await RoleCrew.McpShim.StdioRelay.RunAsync();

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
    Directory.CreateDirectory(bootstrap.profilePath);
    using var ownership = new FileStream(Path.Combine(bootstrap.profilePath, "core.lock"),
        FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    var credentials = new ProfileCredentials(bootstrap.profilePath);
    var journal = new CommittedEvents(bootstrap.profilePath, credentials.Scrub);
    journal.RecoverAfterTakingOwnership();
    async IAsyncEnumerable<WireEvent> Read(string run, long after, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var json in journal.ReadAsync(run, after, ct))
            yield return json.Deserialize<WireEvent>(ProtocolWire.Options)!;
    }
    IAgentRuntime Runtime(ModelSelection selection)
    {
        if (selection.Provider != "codex-local") return ModelRuntime.ForProfile(
            new(selection.Provider, selection.Model, selection.Endpoint, selection.MaxOutputTokens), bootstrap.profilePath, selection.Provider);
        var codex = Environment.GetEnvironmentVariable("ROLECREW_CODEX_EXECUTABLE");
        if (string.IsNullOrEmpty(codex) || !Path.IsPathFullyQualified(codex) || !File.Exists(codex))
            throw new InvalidOperationException("Set ROLECREW_CODEX_EXECUTABLE to the installed Codex executable to use a CLI lead.");
        var state = Directory.CreateDirectory(Path.Combine(bootstrap.profilePath, "cli")).FullName;
        var workspace = Directory.CreateDirectory(Path.Combine(state, "workspace")).FullName;
        var home = Directory.CreateDirectory(Path.Combine(state, "codex-home")).FullName;
        return new CodexRuntime(new(codex, workspace) { LocalModel = selection.Model, IsolatedHome = home });
    }
    using var runs = new RunService(bootstrap.profilePath, Runtime, credentials.Scrub);
    var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate the crew shim executable.");
    string[] shimArgs = Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
        ? [typeof(Bootstrap).Assembly.Location, "--crew-mcp"] : ["--crew-mcp"];
    var crewServing = runs.ServeCrewTools(new("rolecrew-tools-" + Guid.NewGuid().ToString("N"), executable, shimArgs), stop.Token);
    var server = new PipeRpcServer(bootstrap.pipeName, bootstrap.launchToken, new HostMethods(stop, credentials, runs), Read, journal.LastSequence);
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
catch { Console.Error.WriteLine("Core startup or transport failed."); return 1; }

internal sealed record Bootstrap(string pipeName, string launchToken, string profilePath);
