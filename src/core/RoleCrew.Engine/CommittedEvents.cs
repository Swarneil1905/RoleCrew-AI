using System.Runtime.CompilerServices;
using System.Text.Json;
using RoleCrew.EventStore;

namespace RoleCrew.Engine;

// Exposes committed records without allowing Host to depend on EventStore.
public sealed class CommittedEvents(string profilePath, Func<string, string>? redact = null, TimeProvider? clock = null, Func<string>? nextId = null)
{
    private readonly SqliteEventStore store = new(Path.Combine(profilePath, "events.db"), clock, nextEventId: nextId, redact: redact);
    public void RecoverAfterTakingOwnership() => store.RecoverAfterTakingOwnership();
    public void PauseForShutdown() => store.PauseForShutdown();
    public long LastSequence(string run) => store.LastSequence(run);
    public async IAsyncEnumerable<JsonElement> ReadAsync(string run, long after,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (after > store.LastSequence(run)) throw new ArgumentOutOfRangeException(nameof(after));
        var stage = new StageProjection();
        if (after > 0)
            foreach (var entry in store.Read(run).TakeWhile(e => e.Seq <= after))
                stage.Append(entry.Data.Type, entry.Data.Payload);
        while (!ct.IsCancellationRequested)
        {
            foreach (var item in store.Read(run, after))
            {
                var data = item.Data;
                var json = JsonSerializer.Serialize(new { version = data.Version, runId = item.RunId, seq = item.Seq,
                    eventId = data.EventId, type = data.Type, actor = new { kind = data.Actor.Kind, id = data.Actor.Id },
                    at = data.At, payload = data.Payload, stage = stage.Append(data.Type, data.Payload), causationId = data.CausationId, correlationId = data.CorrelationId });
                using var document = JsonDocument.Parse(json);
                yield return document.RootElement.Clone();
                after = item.Seq;
            }
            await Task.Delay(50, ct);
        }
    }
}

