using System.IO.Pipes;
using System.Text;

namespace RoleCrew.CrewMcp;

// Newline-delimited transport for the stdio shim. Line 1 is the session token; the rest are JSON-RPC lines.
public static class CrewMcpPipe
{
    private const int MaxTokenChars = 64;

    public static async Task ServeAsync(CrewMcpServer server, string pipeName, CancellationToken ct, TimeSpan? authTimeout = null)
    {
        var first = true; // Fail loudly if another process already owns this pipe name.
        while (!ct.IsCancellationRequested)
        {
            var options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | (first ? PipeOptions.FirstPipeInstance : 0);
            var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, options);
            first = false;
            try { await pipe.WaitForConnectionAsync(ct); }
            catch { await pipe.DisposeAsync(); throw; }
            _ = Task.Run(() => ConnectionAsync(server, pipe, authTimeout ?? TimeSpan.FromSeconds(5), ct), ct);
        }
    }

    private static async Task ConnectionAsync(CrewMcpServer server, NamedPipeServerStream pipe, TimeSpan authTimeout, CancellationToken ct)
    {
        await using (pipe)
        {
            try
            {
                using var reader = new StreamReader(pipe, new UTF8Encoding(false));
                var lines = new RoleCrew.McpFraming.BoundedMcpReader(reader);
                const int maxRequestChars = RoleCrew.McpFraming.BoundedMcpReader.RequestLimit;
                await using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                string? token;
                using (var auth = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    auth.CancelAfter(authTimeout);
                    token = await lines.ReadAsync(MaxTokenChars, auth.Token, allowFinalLine: false);
                }
                if (token == null || !server.IsValid(token)) return;
                var line = await lines.ReadAsync(maxRequestChars, ct);
                while (line != null)
                {
                    // Keep reading while a tool call runs: end of input means the shim is gone, so cancel the call.
                    using var call = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var next = lines.ReadAsync(maxRequestChars, ct);
                    var work = server.HandleAsync(token, line, call.Token);
                    if (await Task.WhenAny(work, next) == next && (next.IsFaulted || next.IsCanceled || next.Result == null))
                    {
                        call.Cancel();
                        try { await work; } catch (OperationCanceledException) { }
                        return;
                    }
                    if (await work is { } reply) await writer.WriteLineAsync(reply.AsMemory(), ct);
                    line = await next;
                }
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException) { }
            catch (Exception) { } // A broken connection must never take down the core.
        }
    }
}
