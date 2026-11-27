using System.Runtime.CompilerServices;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Host;
using RoleCrew.Protocol;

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
    var journal = new CommittedEvents(bootstrap.profilePath);
    async IAsyncEnumerable<WireEvent> Read(string run, long after, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var json in journal.ReadAsync(run, after, ct))
            yield return json.Deserialize<WireEvent>(ProtocolWire.Options)!;
    }
    var server = new PipeRpcServer(bootstrap.pipeName, bootstrap.launchToken, new HostMethods(stop), Read, journal.LastSequence);
    var serving = server.RunAsync(stop.Token, () => Console.WriteLine("READY"));
    var eof = Task.Run(async () => { while (await Console.In.ReadLineAsync() != null) { } await stop.CancelAsync(); });
    await serving;
    return 0;
}
catch (OperationCanceledException) when (stop.IsCancellationRequested) { return 0; }
catch { Console.Error.WriteLine("Core startup or transport failed."); return 1; }

internal sealed record Bootstrap(string pipeName, string launchToken, string profilePath);
internal sealed class HostMethods(CancellationTokenSource stop) : RpcServerStub
{
    public override Task<Empty> SystemShutdownAsync(Empty parameters, CancellationToken ct)
    {
        // Allow the shutdown acknowledgement to flush before closing the pipe.
        stop.CancelAfter(100);
        return Task.FromResult(new Empty());
    }
}
