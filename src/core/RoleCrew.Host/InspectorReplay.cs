using System.Text;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Runtimes;
using RoleCrew.Runtimes.Fake;

namespace RoleCrew.Host;

internal sealed record ReplayedTool(string Name, bool Ok);
internal sealed record ReplayedTurn(long Attempt, string Agent, string TurnId, string RecordedOutcome, string Text, IReadOnlyList<ReplayedTool> SimulatedTools);

internal static class InspectorReplay
{
    // Historical tool calls use empty simulated arguments and results. No invoker, workspace or
    // network runtime is attached to these sessions.
    internal static async Task<List<ReplayedTurn>> RunAsync(RunTranscript transcript, Func<string, string> redact, CancellationToken ct)
    {
        var turns = new List<ReplayedTurn>();
        var byAttempt = transcript.Events.Where(e => e.Attempt != null).ToLookup(e => e.Attempt!.Value);
        var messages = transcript.Messages.Where(m => m.Attempt != null).ToLookup(m => m.Attempt!.Value);
        foreach (var start in transcript.Events.Where(e => e.Type == "turn.started"))
        {
            ct.ThrowIfCancellationRequested();
            var agent = start.Attributes["agentId"];
            var turn = start.Attributes["turnId"];
            var events = byAttempt[start.Seq];
            var steps = new List<(long Seq, object Step)>();
            steps.AddRange(messages[start.Seq].Select(m => (m.Seq, (object)new { text = m.Text })));
            var results = events.Where(e => e.Type == "tool.completed").ToLookup(e => e.Attributes["toolCallId"]);
            foreach (var tool in events.Where(e => e.Type == "tool.started"))
            {
                var result = results[tool.Attributes["toolCallId"]].FirstOrDefault();
                if (result == null) continue;
                steps.Add((tool.Seq, new { tool = new { name = tool.Attributes["name"], args = "{}", ok = result.Attributes["ok"] == "true" } }));
            }
            var script = JsonSerializer.Serialize(new { turns = new[] { steps.OrderBy(s => s.Seq).Select(s => s.Step) } });
            int id = 0;
            var fake = new FakeRuntime(new Dictionary<string, string> { [agent] = script }, TimeProvider.System, () => $"replay-{++id}");
            await using var session = await fake.StartSessionAsync(new(agent), ct);
            var text = new StringBuilder();
            var tools = new List<ReplayedTool>();
            var startedTools = new Dictionary<string, string>();
            await foreach (var item in session.SendAsync(new(turn, ""), ct))
            {
                switch (item)
                {
                    case TextDelta delta: text.Append(delta.Text); break;
                    case ToolCallStarted call: startedTools.Add(call.ToolCallId, call.Name); break;
                    case ToolCallCompleted result: tools.Add(new(startedTools[result.ToolCallId], result.Ok)); break;
                    case TurnEnded { Reason: not StopReason.Completed }:
                        ct.ThrowIfCancellationRequested();
                        throw new InvalidOperationException("The fake agent could not replay this turn.");
                }
            }
            var ended = events.LastOrDefault(e => e.Type is "turn.completed" or "turn.interrupted");
            var outcome = ended?.Attributes.GetValueOrDefault("stopReason") ?? (ended == null ? "in progress" : "interrupted");
            turns.Add(new(start.Seq, agent, turn, outcome, redact(text.ToString()), tools));
        }
        return turns;
    }
}
