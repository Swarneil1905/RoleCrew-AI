using System.Text.Json;
using System.Text.Json.Nodes;
using RoleCrew.Protocol;

namespace RoleCrew.Host;

internal static class LegacyPeer
{
    private static RunSummaryV11 Summary(RunSummary run) => new() {
        RunId = run.RunId, Goal = run.Goal, CrewId = run.CrewId, State = run.State, LastSeq = run.LastSeq
    };

    internal static object Result(object current) => current switch {
        RunSummary run => Summary(run),
        RunList list => new RunListV11 { Runs = list.Runs.Select(Summary).ToArray() },
        _ => current
    };

    // Preserve the sequence envelope and recorded history. Older peers reject additional payload properties.
    internal static JsonNode CreationBatch(EventsBatch batch)
    {
        var node = JsonSerializer.SerializeToNode(batch, ProtocolWire.Options)!;
        var payload = node["params"]!["events"]![0]!["payload"]!.AsObject();
        payload.Remove("budgetUsd");
        if (payload["lead"] is JsonObject lead) lead.Remove("writes");
        if (payload["workers"] is JsonArray workers)
            foreach (var member in workers) member!.AsObject().Remove("writes");
        return node;
    }
}
