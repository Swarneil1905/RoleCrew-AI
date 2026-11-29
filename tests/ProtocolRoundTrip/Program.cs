using System.Text.Json;
using RoleCrew.Protocol;

Console.InputEncoding = System.Text.Encoding.UTF8;
Console.OutputEncoding = new System.Text.UTF8Encoding(false);

const string turn = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
const string run = "01ARZ3NDEKTSV4RRFFQ69G5FAY";

if (args is ["emit"])
{
    var message = new MessageDeltaEvent {
        EventId = turn, RunId = run, Seq = 1, Version = 1,
        At = DateTimeOffset.UnixEpoch, Actor = new Actor { Kind = ActorKind.Agent, Id = "analyst" },
        Payload = new MessageDelta { TurnId = turn, MessageId = "msg-1", Text = "Profit €42\n第二行" }
    };
    var batch = new EventsBatch { Jsonrpc = "2.0", Method = "events.batch",
        Params = new EventBatchParams { RunId = run, Events = [message] } };
    Console.Write(JsonSerializer.Serialize(batch, ProtocolWire.Options));
}
else if (args is ["read"])
{
    using var input = JsonDocument.Parse(Console.In.ReadToEnd());
    var batch = ProtocolWire.ReadBatch(input.RootElement);
    if (batch?.Params.Events is not [MessageDeltaEvent message, UsageRecordedEvent usage]
        || message.Payload.Text != "Profit €42\n第二行" || usage.Payload.Usd != "0.125"
        || usage.Seq != 2 || usage.RunId != run || usage.Payload.TokensOut != 17)
        throw new Exception("TypeScript reply did not preserve the wire values or event types.");
    Console.Write(JsonSerializer.Serialize(batch, ProtocolWire.Options));
}
else if (args is ["versions"])
{
    foreach (var version in new[] { "1.0.0", "1.23.4", "1.1.0-rc.1+local" })
        ProtocolWire.RequireCompatible(version);
    foreach (var version in new[] { "2.0.0", "0.9.0", "01.0.0", "1", "1.2.3-01", "1.0.0\n" })
    {
        try { ProtocolWire.RequireCompatible(version); }
        catch (ArgumentException) { continue; }
        throw new Exception("Accepted incompatible or malformed version: " + version);
    }
}
else if (args is ["cases"])
{
    using var input = JsonDocument.Parse(Console.In.ReadToEnd());
    var accepted = new List<bool>();
    foreach (var item in input.RootElement.EnumerateArray())
    {
        try
        {
            var value = item.GetProperty("value");
            switch (item.GetProperty("kind").GetString())
            {
                case "request": ProtocolWire.ReadRequest(value); break;
                case "batch": ProtocolWire.ReadBatch(value); break;
                case "response":
                    var request = ProtocolWire.ReadRequest(item.GetProperty("request"));
                    ProtocolWire.ReadResponse(request, value, item.TryGetProperty("peerVersion", out var peer) ? peer.GetString()! : ProtocolVersion.Current);
                    break;
                default: throw new InvalidOperationException("Unknown test operation.");
            }
            accepted.Add(true);
        }
        catch (Exception e) when (e is JsonException or ArgumentException) { accepted.Add(false); }
    }
    Console.Write(JsonSerializer.Serialize(accepted));
}
else { throw new ArgumentException("Unknown test command."); }
