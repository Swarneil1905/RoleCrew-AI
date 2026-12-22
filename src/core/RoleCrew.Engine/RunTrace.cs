using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RoleCrew.EventStore;

namespace RoleCrew.Engine;

public sealed record SpanEvent(long Seq, string Type, DateTimeOffset At);
public sealed record RecordedSpan(string SpanId, string? ParentSpanId, string Name, DateTimeOffset StartedAt, long StartSeq)
{
    public DateTimeOffset? EndedAt { get; internal set; }
    public Dictionary<string, string> Attributes { get; } = new();
    public List<SpanEvent> Events { get; } = [];
}

public sealed partial class RunService
{
    internal static string TraceHash(string value, int bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0, bytes));

    public IReadOnlyList<RecordedSpan> InspectSpans(string run, CancellationToken ct)
    {
        var journal = store.Read(run);
        if (journal.Count == 0) throw new KeyNotFoundException("Run not found.");
        var spans = new List<RecordedSpan>();
        var turns = new Dictionary<string, RecordedSpan>();
        var leases = new Dictionary<string, RecordedSpan>();
        var chats = new Dictionary<string, RecordedSpan>();
        var tools = new Dictionary<(string, string), RecordedSpan>();
        var approvals = new Dictionary<string, (RecordedSpan Span, bool OwnerQuestion)>();
        var handoffs = new Dictionary<string, RecordedSpan>();
        var artifacts = new Dictionary<string, string>();
        var previews = new Dictionary<string, JsonElement>();
        RecordedSpan Start(string name, StoredEvent e, RecordedSpan? parent)
        {
            var id = TraceHash($"{run}\0{e.Seq.ToString(CultureInfo.InvariantCulture)}\0{name}", 8);
            var span = new RecordedSpan(id, parent?.SpanId, name, e.Data.At, e.Seq);
            spans.Add(span);
            if (name is "invoke_agent" or "chat" or "execute_tool") span.Attributes["gen_ai.operation.name"] = name;
            return span;
        }
        void Attribute(RecordedSpan span, string key, string? value)
        {
            if (value != null) span.Attributes[key] = store.Redact(value);
        }
        static string? Field(JsonElement obj, string key) =>
            obj.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number ? v.ToString() : null;
        void Preview(RecordedSpan span, string? id)
        {
            if (id == null || !previews.TryGetValue(id, out var preview)) return;
            Attribute(span, "rolecrew.preview.id", id);
            Attribute(span, "rolecrew.packet.hash", Field(preview, "packetHash"));
            if (Field(preview, "packet") is { } packet)
                span.Attributes["rolecrew.packet.bytes"] = Encoding.UTF8.GetByteCount(packet).ToString(CultureInfo.InvariantCulture);
            Attribute(span, "gen_ai.provider.name", Field(preview, "provider"));
            Attribute(span, "gen_ai.request.model", Field(preview, "model"));
        }
        var root = Start("run", journal[0], null);
        foreach (var e in journal)
        {
            ct.ThrowIfCancellationRequested();
            var data = e.Data;
            var payload = data.Payload;
            string? Get(string key) => Field(payload, key);
            var turnId = Get("turnId") ?? "";
            var turn = leases.GetValueOrDefault(data.CausationId ?? "") ?? turns.GetValueOrDefault(turnId);
            var chat = chats.GetValueOrDefault(turn?.SpanId ?? "");
            var callId = Get("toolCallId") ?? Get("handoffId") ?? "";
            var toolKey = (turn?.SpanId ?? "", callId);
            var current = turn ?? root;
            switch (data.Type)
            {
                case "run.state_changed":
                    var state = Get("to");
                    if (state is "completed" or "failed" or "cancelled") root.EndedAt = data.At;
                    if (state is "paused" or "cancelled" or "failed" or "needs_reconciliation")
                    {
                        foreach (var pending in approvals.ToArray())
                        {
                            if (state == "needs_reconciliation" && pending.Value.OwnerQuestion) continue;
                            pending.Value.Span.EndedAt = data.At;
                            Attribute(pending.Value.Span, "rolecrew.outcome", "expired");
                            approvals.Remove(pending.Key);
                        }
                    }
                    break;
                case "rolecrew.dispatch.previewed":
                    previews[Get("previewId")!] = payload;
                    break;
                case "turn.started":
                    // The delegation engine names the worker attempt after the exact handoff.
                    var parent = DelegationRound.WorkerHandoff(turnId) is { } id
                        ? handoffs.GetValueOrDefault(id) : null;
                    parent ??= turns.GetValueOrDefault(Get("parentTurnId") ?? "");
                    current = Start("invoke_agent", e, parent ?? root);
                    turns[turnId] = leases[data.EventId] = current;
                    Attribute(current, "gen_ai.agent.id", Get("agentId"));
                    Attribute(current, "rolecrew.turn.id", turnId);
                    Preview(current, Get("previewId"));
                    chat = chats[current.SpanId] = Start("chat", e, current);
                    Preview(chat, Get("previewId"));
                    if (parent != null) Preview(parent, Get("previewId"));
                    break;
                case "turn.completed":
                case "turn.interrupted":
                    if (turn == null) break;
                    turn.EndedAt = data.At;
                    chat!.EndedAt = data.At;
                    var outcome = Get("stopReason") ?? "interrupted";
                    Attribute(turn, "rolecrew.outcome", outcome);
                    Attribute(chat, "rolecrew.outcome", outcome);
                    break;
                case "tool.started":
                    current = tools[toolKey] = Start("execute_tool", e, chat ?? current);
                    Attribute(current, "gen_ai.tool.name", Get("name"));
                    break;
                case "tool.completed":
                    if (!tools.Remove(toolKey, out var tool)) break;
                    current = tool;
                    current.EndedAt = data.At;
                    if (payload.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False)
                        Attribute(current, "rolecrew.outcome", "failed");
                    break;
                case "rolecrew.handoff.started":
                    var caller = tools.GetValueOrDefault(toolKey);
                    if (caller == null && turn != null)
                    {
                        // ModelRuntime and the handoff coordinator issue independent IDs. When only one
                        // delegate call is open on this attempt it is the suspended caller.
                        var candidates = tools.Where(t => t.Key.Item1 == turn.SpanId &&
                            t.Value.Attributes.GetValueOrDefault("gen_ai.tool.name") == "delegate").Take(2).ToArray();
                        if (candidates.Length == 1) caller = candidates[0].Value;
                    }
                    current = handoffs[callId] = Start("handoff", e, caller ?? current);
                    Attribute(current, "rolecrew.from.agent", Get("fromAgent"));
                    Attribute(current, "rolecrew.to.agent", Get("toAgent"));
                    break;
                case "rolecrew.artifact.recorded":
                    artifacts[Get("artifactId")!] = Get("blobHash")!;
                    break;
                case "rolecrew.handoff.completed":
                    if (!handoffs.TryGetValue(callId, out var handoff)) break;
                    current = handoff;
                    current.EndedAt = data.At;
                    Attribute(current, "rolecrew.outcome", Get("status"));
                    Attribute(current, "rolecrew.artifact.hash", artifacts.GetValueOrDefault(Get("artifactId") ?? ""));
                    break;
                case "rolecrew.approval.requested":
                    current = Start("approval", e, current);
                    approvals[Get("approvalId")!] = (current, Get("kind") == "ask_human" && turnId.Length == 0);
                    Attribute(current, "rolecrew.approval.kind", Get("kind"));
                    Preview(current, Get("previewId"));
                    break;
                case "rolecrew.approval.decided":
                    if (!approvals.Remove(Get("approvalId")!, out var approval)) break;
                    current = approval.Span;
                    current.EndedAt = data.At;
                    Attribute(current, "rolecrew.approval.decision", Get("decision"));
                    break;
                case "rolecrew.model.finished":
                    Attribute(current, "rolecrew.reply_issue", Get("replyIssue"));
                    Attribute(chat ?? current, "gen_ai.response.finish_reasons", Get("finishReason"));
                    break;
                case "rolecrew.usage.recorded":
                    current = chat ?? current;
                    Attribute(current, "gen_ai.usage.input_tokens", Get("tokensIn"));
                    Attribute(current, "gen_ai.usage.output_tokens", Get("tokensOut"));
                    Attribute(current, "rolecrew.cost.usd", Get("usd"));
                    Attribute(current, "rolecrew.price.status", Get("priceStatus"));
                    break;
                case "message.started":
                case "message.delta":
                case "message.completed":
                    current = chat ?? current;
                    break;
            }
            current.Events.Add(new(e.Seq, data.Type, data.At));
        }
        return spans;
    }
}
