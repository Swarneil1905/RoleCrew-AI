using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RoleCrew.Engine;

public sealed partial class RunService
{
    public string ExportLocalTrace(string run, IReadOnlyList<RecordedSpan> spans)
    {
        var traceId = TraceHash(run, 16);
        var last = spans.SelectMany(s => s.Events).Max(e => e.At);
        static string Nanos(DateTimeOffset at) => ((decimal)(at.UtcTicks - DateTime.UnixEpoch.Ticks) * 100).ToString(CultureInfo.InvariantCulture);
        static object StringValue(string value) => new { stringValue = value };
        static object Attr(string key, object value) => new { key, value };
        object Encode(RecordedSpan span)
        {
            var attributes = new List<object>();
            foreach (var (key, value) in span.Attributes)
            {
                if (key is "gen_ai.usage.input_tokens" or "gen_ai.usage.output_tokens" or "rolecrew.packet.bytes")
                {
                    if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                        attributes.Add(Attr(key, new { intValue = value }));
                }
                else attributes.Add(Attr(key, StringValue(value)));
            }
            if (span.EndedAt == null) attributes.Add(Attr("rolecrew.incomplete", new { boolValue = true }));
            var end = span.EndedAt ?? last;
            return new { traceId, spanId = span.SpanId, parentSpanId = span.ParentSpanId, name = span.Name,
                kind = span.Name == "chat" ? 3 : 1, startTimeUnixNano = Nanos(span.StartedAt),
                endTimeUnixNano = Nanos(end < span.StartedAt ? span.StartedAt : end),
                attributes, status = new { code = span.Attributes.GetValueOrDefault("rolecrew.outcome") == "failed" ? 2 : 0 },
                events = span.Events.Select(e => new { timeUnixNano = Nanos(e.At), name = e.Type,
                    attributes = new[] { Attr("rolecrew.event.seq", new { intValue = e.Seq.ToString(CultureInfo.InvariantCulture) }) } }) };
        }
        var resource = new { attributes = new[] { Attr("service.name", StringValue("rolecrew")) } };
        var scopeSpans = new[] { new { scope = new { name = "RoleCrew.Engine" }, spans = spans.Select(Encode) } };
        var batch = new { resourceSpans = new[] { new { resource, scopeSpans } } };
        return SaveLocalExport("otlp", output => JsonSerializer.Serialize(output, batch,
            new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull }));
    }
}
