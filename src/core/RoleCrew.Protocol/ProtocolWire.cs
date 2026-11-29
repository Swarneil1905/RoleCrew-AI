using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Json.Schema;

namespace RoleCrew.Protocol;

public static class ProtocolWire
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerOptions.Default)
    {
        AllowOutOfOrderMetadataProperties = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true
    };

    private static readonly Regex SemVer = new(ProtocolVersion.Pattern, RegexOptions.CultureInvariant);
    private static readonly EvaluationOptions Evaluation = new() { RequireFormatValidation = true };
    private static readonly BuildOptions Build = new() { SchemaRegistry = new SchemaRegistry() };
    private static readonly JsonSchema Contract = LoadContract();
    private static readonly ConcurrentDictionary<string, JsonSchema> Definitions = new();

    private static JsonSchema LoadContract()
    {
        using var stream = typeof(ProtocolWire).Assembly.GetManifestResourceStream("RoleCrew.Protocol.schema.json")
            ?? throw new InvalidOperationException("Missing embedded protocol schema.");
        using var reader = new StreamReader(stream);
        var schema = JsonSchema.FromText(reader.ReadToEnd(), Build);
        Build.SchemaRegistry.Register(schema);
        return schema;
    }

    private static void Validate(string reference, JsonElement value)
    {
        var schema = Definitions.GetOrAdd(reference, key => JsonSchema.FromText(
            JsonSerializer.Serialize(new Dictionary<string, string> { ["$ref"] = Contract.BaseUri + key }), Build));
        if (!schema.Evaluate(value, Evaluation).IsValid)
            throw new JsonException("Invalid protocol data for " + reference + ".");
    }

    public static void RequireCompatible(string version)
    {
        if (version is null || !SemVer.IsMatch(version) ||
            version.Split('.')[0] != ProtocolVersion.Current.Split('.')[0])
            throw new ArgumentException("Invalid or incompatible protocol version.");
    }

    public static bool UsesLegacySummaries(string version)
    {
        RequireCompatible(version);
        return version.Split('.')[1] is "0" or "1";
    }

    public static RpcRequest ReadRequest(JsonElement value)
    {
        Validate("#/$defs/RpcRequest", value);
        var request = value.Deserialize<RpcRequest>(Options)!;
        if (request is SystemHelloRequest hello) RequireCompatible(hello.Params.ClientVersion);
        return request;
    }

    public static EventsBatch ReadBatch(JsonElement value)
    {
        Validate("#/$defs/EventsBatch", value);
        var batch = value.Deserialize<EventsBatch>(Options)!;
        long? previous = null;
        foreach (var item in batch.Params.Events)
        {
            if (item.RunId != batch.Params.RunId || (previous.HasValue && item.Seq != previous + 1))
                throw new JsonException("Event batch must contain contiguous events from one run.");
            previous = item.Seq;
        }
        return batch;
    }

    // A JSON-RPC success has no method tag. Decode its result using the outstanding request.
    public static object ReadResponse(RpcRequest request, JsonElement value, string peerVersion = ProtocolVersion.Current)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("id", out var id)
            || id.ValueKind != JsonValueKind.String || id.GetString() != request.Id)
            throw new JsonException("Mismatched response ID.");
        if (value.TryGetProperty("error", out _))
        {
            Validate("#/$defs/RpcFailure", value);
            return value.Deserialize<RpcFailure>(Options)!.Error;
        }
        Validate("#/$defs/RpcSuccess", value);
        var (schema, type) = RpcMethods.ResultFor(request);
        if (UsesLegacySummaries(peerVersion))
        {
            if (type == typeof(RunSummary)) (schema, type) = ("#/$defs/RunSummaryV11", typeof(RunSummaryV11));
            else if (type == typeof(RunList)) (schema, type) = ("#/$defs/RunListV11", typeof(RunListV11));
        }
        var result = value.GetProperty("result");
        Validate(schema, result);
        var decoded = result.Deserialize(type, Options)!;
        if (decoded is HelloResult hello) RequireCompatible(hello.ProtocolVersion);
        return decoded;
    }
}
