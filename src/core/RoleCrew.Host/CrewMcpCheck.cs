using System.Diagnostics;
using System.Text;
using System.Text.Json;
using RoleCrew.Domain;
using RoleCrew.Engine;
using RoleCrew.Runtimes;
using RoleCrew.Runtimes.Fake;

namespace RoleCrew.Host;

internal static class CrewMcpCheck
{
    internal static CrewMcpEndpoint LocalEndpoint()
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate the crew shim executable.");
        string[] args = Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? [typeof(CrewMcpCheck).Assembly.Location, "--crew-mcp"] : ["--crew-mcp"];
        return new("rolecrew-tools-" + Guid.NewGuid().ToString("N"), executable, args);
    }

    // The disposable lead holds a real lease so a stdio client receives exactly the grant a CLI turn gets.
    private sealed class ProbeRuntime : IAgentRuntime
    {
        private readonly FakeRuntime fixture = new(new Dictionary<string, string> { ["lead"] = "turns: [[{delayMs: 30000}, {text: done}]]" },
            TimeProvider.System, () => Guid.NewGuid().ToString("N"));
        public TaskCompletionSource<McpServerSpec> Server { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public RuntimeKind Kind => RuntimeKind.CodexAppServer;
        public Task<RuntimeProbe> ProbeAsync(CancellationToken ct) => Task.FromResult(new RuntimeProbe(true));
        public Task<IAgentSession> StartSessionAsync(SessionStart start, CancellationToken ct)
        {
            Server.SetResult(start.Mcp ?? throw new InvalidOperationException("Missing CLI tool server."));
            return fixture.StartSessionAsync(start, ct);
        }
    }

    public static async Task<int> RunAsync()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var profile = Directory.CreateTempSubdirectory("rolecrew-mcp-check-");
        try
        {
            var agents = new AgentLibrary(profile.FullName, profile.FullName);
            foreach (var id in new[] { "lead", "analyst" })
                agents.Save(id, $"---\nname: {id}\ndescription: MCP transport check\n---\n", stop.Token);
            var crews = new CrewLibrary(profile.FullName, profile.FullName);
            crews.Save("check", "name: check\nmode: delegation\nmain: {agent: lead, access: write}\nsubagents: [{agent: analyst}]\n", stop.Token);
            var probe = new ProbeRuntime();
            using var runs = new RunService(profile.FullName, _ => probe);
            var serving = runs.ServeCrewTools(LocalEndpoint(), stop.Token);
            try
            {
                var run = runs.Start("ollama:diagnostic", profile.FullName, "Check crew tools", 16000, 0, crews, "check", stop.Token);
                var preview = runs.Preview(run.RunId);
                runs.Approve(preview.PreviewId, preview.ConsentScope);
                try
                {
                    var server = await probe.Server.Task.WaitAsync(stop.Token);
                    await InspectShim(server, stop.Token);
                }
                finally { await runs.StopAsync(run.RunId); }
            }
            finally
            {
                await stop.CancelAsync();
                try { await serving; } catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("Crew MCP check failed: " + error.GetType().Name);
            return 1;
        }
        finally { profile.Delete(recursive: true); }
    }

    private static async Task InspectShim(McpServerSpec server, CancellationToken ct)
    {
        var launch = new ProcessStartInfo(server.Command)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false,
            CreateNoWindow = true, StandardInputEncoding = new UTF8Encoding(false)
        };
        foreach (var arg in server.Args) launch.ArgumentList.Add(arg);
        foreach (var (key, value) in server.Env) launch.Environment[key] = value;
        using var child = Process.Start(launch) ?? throw new IOException("Could not launch the packaged MCP shim.");
        try
        {
            async Task<JsonElement> Call(int id, string method, object parameters)
            {
                await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = parameters }).AsMemory(), ct);
                var line = await child.StandardOutput.ReadLineAsync(ct) ?? throw new EndOfStreamException();
                using var json = JsonDocument.Parse(line);
                if (json.RootElement.GetProperty("id").GetInt32() != id) throw new IOException("Unexpected response ID.");
                return json.RootElement.GetProperty("result").Clone();
            }
            await Call(1, "initialize", new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "rolecrew-check", version = "1" } });
            await child.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
            var result = await Call(2, "tools/list", new { });
            var names = result.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Order().ToArray();
            if (!names.SequenceEqual(["ask_human", "delegate", "post_message", "request_review", "update_ledger"]))
                throw new InvalidDataException("The MCP server reported an incomplete tool list.");
            var posted = await Call(3, "tools/call", new { name = "post_message", arguments = new { text = "MCP connected.", to = new[] { "analyst" } } });
            if (posted.GetProperty("isError").GetBoolean()) throw new IOException("The MCP server rejected the diagnostic message.");
            child.StandardInput.Close();
            await child.WaitForExitAsync(ct);
            if (child.ExitCode != 0) throw new IOException("The MCP shim exited unsuccessfully.");
            Console.WriteLine($"Scoped stdio session passed. Available tools: {string.Join(", ", names)}. Sent a message to analyst.");
        }
        finally { if (!child.HasExited) child.Kill(entireProcessTree: true); }
    }
}
