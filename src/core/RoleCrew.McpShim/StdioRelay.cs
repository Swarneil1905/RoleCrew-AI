using System.IO.Pipes;
using System.Text;

namespace RoleCrew.McpShim;

internal static class StdioRelay
{
    public static async Task<int> RunAsync()
    {
        // Stdio MCP shim for CLI agents. The core issues the token and pipe name for exactly one run's turn.
        var pipeName = Environment.GetEnvironmentVariable("ROLECREW_MCP_PIPE");
        var token = Environment.GetEnvironmentVariable("ROLECREW_MCP_TOKEN");
        if (string.IsNullOrEmpty(pipeName) || string.IsNullOrEmpty(token))
        {
            Console.Error.WriteLine("rolecrew-mcp is only usable inside a RoleCrew run.");
            return 1;
        }
        var utf8 = new UTF8Encoding(false);
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try { await pipe.ConnectAsync(10000); }
        catch (Exception error) when (error is TimeoutException or IOException)
        {
            Console.Error.WriteLine("rolecrew-mcp could not reach the RoleCrew run.");
            return 1;
        }
        using var fromCore = new StreamReader(pipe, utf8);
        await using var toCore = new StreamWriter(pipe, utf8) { AutoFlush = true, NewLine = "\n" };
        try
        {
            await toCore.WriteLineAsync(token);
            using var input = new StreamReader(Console.OpenStandardInput(), utf8);
            var requests = new RoleCrew.McpFraming.BoundedMcpReader(input);
            await using var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true, NewLine = "\n" };
            var replies = Task.Run(async () => { while (await fromCore.ReadLineAsync() is { } reply) await output.WriteLineAsync(reply); });
            while (await requests.ReadAsync(RoleCrew.McpFraming.BoundedMcpReader.RequestLimit, default) is { } line)
                if (line.Length > 0) await toCore.WriteLineAsync(line);
            await Task.WhenAny(replies, Task.Delay(1000));
            return 0;
        }
        catch (Exception error) when (error is TimeoutException or IOException)
        {
            Console.Error.WriteLine("rolecrew-mcp lost its connection to the RoleCrew run.");
            return 1;
        }
    }
}
