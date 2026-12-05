using System.Text.Json;
using RoleCrew.EventStore;

namespace RoleCrew.Engine;

public sealed record ProviderConnection(string ConnectionId, string Provider, string Endpoint, string Label,
    bool? Reachable, long? ModelCount, string? Message);

public sealed record ModelPrefs(IReadOnlyDictionary<(string Connection, string Model), bool> Enabled,
    IReadOnlyDictionary<(string Connection, string Model), (string Input, string Output)> Prices);

public sealed record ListedPrice(string Input, string Output, string AsOf);

/// <summary>Host reaches the bundled price table through Engine, which owns the Policy dependency.</summary>
public static class BundledPrices
{
    public static ListedPrice? Find(string provider, string modelId) =>
        RoleCrew.Policy.PriceTable.Find(provider, modelId) is { } p ? new(p.Input, p.Output, p.AsOf) : null;
}

/// <summary>Provider connections live in the reserved profile event stream; the connections table is a projection of it.</summary>
public sealed class ProfileConnections(string profilePath, Func<string, string>? redact = null, TimeProvider? clock = null, Func<string>? nextId = null)
{
    private const string Stream = SqliteEventStore.ProfileStream;
    private readonly object gate = new();
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly Func<string> nextId = nextId ?? (() => Guid.NewGuid().ToString("N"));
    private readonly SqliteEventStore store = new(Path.Combine(profilePath, "events.db"), clock, nextEventId: nextId, redact: redact);
    private static readonly EventActor Owner = new("user", "owner");

    /// <summary>Lists connections; a brand-new profile first gets the local Ollama connection.</summary>
    public IReadOnlyList<ProviderConnection> List() { lock (gate) { Seed(); return Read(); } }

    private void Seed()
    {
        if (store.LastSequence(Stream) == 0) Append(Added("ollama", "ollama", "http://localhost:11434", "Ollama"));
    }

    public ProviderConnection Add(string provider, string endpoint, string label)
    {
        lock (gate)
        {
            Seed();
            if (Read().Any(c => c.ConnectionId == provider)) throw new InvalidOperationException("This provider is already connected.");
            Append(Added(provider, provider, endpoint, label));
            return Read().Single(c => c.ConnectionId == provider);
        }
    }

    public ProviderConnection? Find(string connectionId) { lock (gate) { Seed(); return Read().SingleOrDefault(c => c.ConnectionId == connectionId); } }

    public void Remove(string connectionId)
    {
        lock (gate)
        {
            if (Read().All(c => c.ConnectionId != connectionId)) throw new KeyNotFoundException("Unknown connection.");
            Append(Event("connection.removed", new { connectionId }));
        }
    }

    public void RecordTest(string connectionId, bool reachable, long modelCount, string message)
    {
        lock (gate)
        {
            if (Read().All(c => c.ConnectionId != connectionId)) throw new KeyNotFoundException("Unknown connection.");
            Append(Event("connection.tested", new { connectionId, reachable, modelCount, message }));
        }
    }

    /// <summary>Records that a key was saved for the connection. The event holds the connection id and the time, never the key.</summary>
    public void RecordKeySet(string connectionId)
    {
        lock (gate)
        {
            if (Read().All(c => c.ConnectionId != connectionId)) throw new KeyNotFoundException("Unknown connection.");
            Append(Event("connection.key_set", new { connectionId }));
        }
    }

    /// <summary>When the key was last saved, or null if it was saved before this was recorded or the connection was re-added since.</summary>
    public DateTimeOffset? KeyChangedAt(string connectionId)
    {
        lock (gate)
        {
            DateTimeOffset? at = null;
            foreach (var item in store.Read(Stream))
            {
                var d = item.Data;
                var same = d.Payload.ValueKind == JsonValueKind.Object && d.Payload.TryGetProperty("connectionId", out var id) && id.GetString() == connectionId;
                if (!same) continue;
                if (d.Type == "connection.key_set") at = d.At;
                else if (d.Type is "connection.added" or "connection.removed") at = null;
            }
            return at;
        }
    }

    public ModelPrefs Preferences()
    {
        lock (gate) { var p = store.Preferences(); return new(p.Enabled, p.Prices); }
    }

    public void SetEnabled(string connectionId, string modelId, bool enabled)
    {
        lock (gate)
        {
            if (Read().All(c => c.ConnectionId != connectionId)) throw new KeyNotFoundException("Unknown connection.");
            Append(Event("model.enabled_changed", new { connectionId, modelId, enabled }));
        }
    }

    /// <summary>Records a model download or removal on the profile stream. Only the model.pull_* and model.removed types are accepted.</summary>
    public void RecordModelEvent(string type, object payload)
    {
        if (type is not ("model.pull_progress" or "model.pull_completed" or "model.pull_failed" or "model.removed"))
            throw new ArgumentException("Unknown model event.");
        lock (gate) Append(Event(type, payload));
    }

    public void SetPrice(string connectionId, string modelId, string inputPerMillion, string outputPerMillion)
    {
        lock (gate)
        {
            if (Read().All(c => c.ConnectionId != connectionId)) throw new KeyNotFoundException("Unknown connection.");
            Append(Event("price.set", new { connectionId, modelId, inputPerMillion, outputPerMillion }));
        }
    }

    private IReadOnlyList<ProviderConnection> Read() => store.Connections()
        .Select(c => new ProviderConnection(c.ConnectionId, c.Provider, c.Endpoint, c.Label, c.Reachable, c.ModelCount, c.Message)).ToArray();
    private void Append(EventData item) => store.Append(Stream, store.LastSequence(Stream), item);
    private EventData Added(string id, string provider, string endpoint, string label) =>
        Event("connection.added", new { connectionId = id, provider, endpoint, label });
    private EventData Event(string type, object payload) =>
        new(nextId(), type, Owner, clock.GetUtcNow(), JsonSerializer.SerializeToElement(payload));
}
