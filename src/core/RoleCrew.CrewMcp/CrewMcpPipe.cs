using System.IO.Pipes;
using System.Text;

namespace RoleCrew.CrewMcp;

// Newline-delimited transport for the stdio shim. Line 1 is the session token; the rest are JSON-RPC lines.
public static class CrewMcpPipe
{
    public static async Task ServeAsync(CrewMcpServer server, string pipeName, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try { await pipe.WaitForConnectionAsync(ct); }
            catch { await pipe.DisposeAsync(); throw; }
            _ = Task.Run(() => ConnectionAsync(server, pipe, ct), ct);
        }
    }

    private static async Task ConnectionAsync(CrewMcpServer server, NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using (pipe)
        {
            try
            {
                using var reader = new StreamReader(pipe, new UTF8Encoding(false));
                await using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                var token = await reader.ReadLineAsync(ct);
                if (token == null || !server.IsValid(token)) return;
                while (await reader.ReadLineAsync(ct) is { } line)
                    if (await server.HandleAsync(token, line, ct) is { } reply) await writer.WriteLineAsync(reply.AsMemory(), ct);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException) { }
        }
    }
}
