using System.Text;
using System.Text.Json;

namespace RoleCrew.Engine;

public sealed record TranscriptMessage(long Seq, string Actor, long? Attempt, string Text);
public sealed record TranscriptEvent(long Seq, DateTimeOffset At, string Type, long? Attempt, Dictionary<string, string> Attributes);
public sealed record RunTranscript(string RunId, long LastSeq, List<TranscriptMessage> Messages, List<TranscriptEvent> Events);

public sealed partial class RunService
{
    // Export only transcript metadata. Opaque tool arguments, file bodies, consent tokens and
    // provider endpoints are never needed to replay a recorded conversation.
    private static readonly string[] TranscriptFields = ["turnId", "agentId", "handoffId", "fromAgent", "toAgent",
        "name", "toolCallId", "artifactId", "kind", "blobHash", "decision", "from", "to", "stopReason",
        "tokensIn", "tokensOut", "usd", "priceStatus", "status", "ok", "code", "argsDigest", "resultDigest"];

    public string RedactInspectorText(string text) => store.Redact(text);
    public string ReadInspectorPacket(string previewId) => store.Redact(policy.GetPreview(previewId).Request.Packet);

    public RunTranscript ReadTranscript(string run, CancellationToken ct)
    {
        var journal = store.Read(run);
        if (journal.Count == 0) throw new KeyNotFoundException("Run not found.");
        var events = new List<TranscriptEvent>();
        var messages = new List<(long Seq, string Actor, long? Attempt, StringBuilder Text)>();
        var turns = new Dictionary<string, long>();
        var leases = new Dictionary<string, long>();
        var buffers = new Dictionary<(long?, string), StringBuilder>();
        foreach (var e in journal)
        {
            ct.ThrowIfCancellationRequested();
            var data = e.Data;
            var p = data.Payload;
            string? Field(string key) => p.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var turn = Field("turnId");
            if (data.Type == "turn.started") turns[turn!] = leases[data.EventId] = e.Seq;
            long? attempt = leases.TryGetValue(data.CausationId ?? "", out var lease) ? lease :
                turns.TryGetValue(turn ?? "", out var current) ? current : null;
            var actor = store.Redact(data.Actor.Id ?? data.Actor.Kind);
            if (data.Type == "message.user_posted")
                messages.Add((e.Seq, actor, attempt, new StringBuilder(Field("text"))));
            if (data.Type is "message.started" or "message.delta")
            {
                var key = (attempt, Field("messageId")!);
                if (!buffers.TryGetValue(key, out var text))
                {
                    buffers[key] = text = new StringBuilder();
                    messages.Add((e.Seq, actor, attempt, text));
                }
                if (data.Type == "message.delta") text.Append(Field("text"));
            }
            var attributes = new Dictionary<string, string>();
            foreach (var key in TranscriptFields)
            {
                if (!p.TryGetProperty(key, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Array or JsonValueKind.Object) continue;
                attributes[key] = store.Redact(value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText());
            }
            events.Add(new(e.Seq, data.At, data.Type, attempt, attributes));
        }
        // A secret first registered after the run may straddle multiple message deltas.
        return new(store.Redact(run), journal[^1].Seq, messages.Select(m =>
            new TranscriptMessage(m.Seq, m.Actor, m.Attempt, store.Redact(m.Text.ToString()))).ToList(), events);
    }
}
