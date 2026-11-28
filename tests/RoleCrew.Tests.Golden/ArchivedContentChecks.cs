using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Host;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private static async Task VerifyArchivedContent(string profile, string preview)
    {
        var store = new SqliteEventStore(Path.Combine(profile, "events.db"));
        var run = "joined-messages";
        EventData Owner(string type, object payload) => new(Guid.NewGuid().ToString(), type, new("user", "owner"),
            DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(payload));
        store.Append(run, 0,
            Owner("run.created", new { crewId = "fixture", crewSnapshotHash = "fixture", goal = "Replay", workspace = "test" }),
            Owner("run.state_changed", new { from = "planned", to = "running", reason = "fixture" }));
        var lease = store.Acquire(run, "turn", "agent", preview, TimeSpan.FromMinutes(2), AttemptEffect.ReadOnly);
        EventData Agent(string type, object payload) => new(Guid.NewGuid().ToString(), type, new("agent", "agent"),
            DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(payload), CausationId: lease.LeaseId);
        foreach (var (id, text) in new[] { ("a", "late-"), ("b", "token 🚀") })
        {
            var message = new { turnId = lease.TurnId, messageId = id };
            store.AppendTurn(lease, store.LastSequence(run), Agent("message.started", message),
                Agent("message.delta", new { turnId = lease.TurnId, messageId = id, text }), Agent("message.completed", message));
        }
        using var stop = new CancellationTokenSource();
        using var runs = new RunService(profile, _ => throw new Exception("Replay contacted a runtime."),
            value => value.Replace("Exact packet", "[REDACTED]").Replace("late-token", "[REDACTED]"));
        var host = new HostMethods(stop, new ProfileCredentials(profile), runs);
        var blob = await host.InspectorBlobAsync(new() { PreviewId = preview }, default);
        if (blob.Content != "[REDACTED]" || runs.Preview(preview).Request.Packet != "Exact packet")
            throw new Exception("Historical packet inspection exposed a credential or altered the signed dispatch packet.");
        var replay = await host.RunsExportAsync(new() { RunId = run, Replay = true }, default);
        using var output = JsonDocument.Parse(File.ReadAllText(replay.ArtifactId));
        if (output.RootElement.GetProperty("turns")[0].GetProperty("text").GetString() != "[REDACTED] 🚀")
            throw new Exception("Fake replay exposed a credential across distinct messages or damaged Unicode.");
    }
}
