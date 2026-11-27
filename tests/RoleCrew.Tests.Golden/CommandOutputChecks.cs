using System.Runtime.CompilerServices;
using System.Text.Json;
using RoleCrew.Domain;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Runtimes;

namespace RoleCrew.Tests.Golden;
internal static partial class Program
{
    private sealed class CommandOutputPeer : IAgentRuntime, IAgentSession
    {
        public RuntimeKind Kind => RuntimeKind.CodexAppServer;
        public Task<RuntimeProbe> ProbeAsync(CancellationToken ct) => Task.FromResult(new RuntimeProbe(true));
        public Task<IAgentSession> StartSessionAsync(SessionStart start, CancellationToken ct) => Task.FromResult<IAgentSession>(this);
        public async IAsyncEnumerable<RuntimeEvent> SendAsync(TurnInput input, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            yield return new ToolCallStarted("command", "commandExecution", JsonSerializer.SerializeToElement(new { command = "private arguments" }));
            yield return new ToolCallCompleted("command", true, JsonSerializer.SerializeToElement(new { other = "private result" }))
                { TerminalText = "Built report with private-key-value." };
            yield return new RoleCrew.Runtimes.Usage(null, null, null, null);
            yield return new TurnEnded(StopReason.Completed);
        }
        public Task RespondAsync(string id, ApprovalDecision decision, CancellationToken ct) => throw new NotSupportedException();
        public Task CancelAsync(CancellationToken ct) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static async Task CommandOutputChecks()
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-output-");
        try
        {
            using var engine = new RunService(folder.FullName, _ => new CommandOutputPeer(),
                text => text.Replace("private-key-value", "[REDACTED]"));
            var run = engine.Start("ollama:fixture", "fixture", "Build the report.");
            var preview = engine.Preview(run.RunId);
            engine.Approve(preview.PreviewId, preview.ConsentScope);
            await engine.WaitAsync(run.RunId);
            var journal = new SqliteEventStore(Path.Combine(folder.FullName, "events.db"));
            var receipt = journal.Read(run.RunId).Single(item => item.Data.Type == "tool.completed").Data;
            if (engine.Get(run.RunId).State != "completed" || receipt.Actor.Id != preview.Request.AgentId ||
                receipt.Payload.GetProperty("text").GetString() != "Built report with [REDACTED]." ||
                journal.Read(run.RunId).Any(item => item.Data.Payload.GetRawText().Contains("private")))
                throw new Exception("Command output lost its source or exceeded the journal disclosure scope");
        }
        finally { folder.Delete(true); }
    }
}
