using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Host;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private static async Task VerifyRunTrace(string profile)
    {
        using var stop = new CancellationTokenSource();
        using var runs = new RunService(profile, _ => throw new Exception("Tracing contacted a runtime."),
            value => value == "11" ? "[REDACTED]" : value.Replace("fixture-model", "[REDACTED]"));
        var host = new HostMethods(stop, new ProfileCredentials(profile), runs);
        var spans = (await host.InspectorSpansAsync(new() { RunId = Run }, default)).Spans;
        var worker = spans.Single(s => s.Name == "invoke_agent" && s.Attributes!.Any(a => a.Key == "gen_ai.agent.id" && a.Value == "analyst"));
        var handoff = spans.Single(s => s.Name == "handoff");
        var tool = spans.Single(s => s.Name == "execute_tool");
        var chat = spans.Single(s => s.Name == "chat" && s.ParentSpanId == worker.SpanId);
        if (worker.ParentSpanId != handoff.SpanId || handoff.ParentSpanId != tool.SpanId ||
            !chat.Attributes!.Any(a => a.Key == "gen_ai.usage.input_tokens" && a.Value == "8") ||
            !chat.Attributes!.Any(a => a.Key == "rolecrew.cost.usd" && a.Value == "0") ||
            !spans.Any(s => s.Name == "approval" && s.EndedAt != null) ||
            !handoff.Attributes!.Any(a => a.Key == "rolecrew.artifact.hash") ||
            spans.SelectMany(s => s.Events!).Select(e => e.Seq).Distinct().Count() != 32)
            throw new Exception("Trace lost a committed operation, a parent or its usage.");
        var tail = await host.InspectorSpansAsync(new() { RunId = Run, AfterSeq = 25 }, default);
        if (tail.Spans.SelectMany(s => s.Events!).Any(e => e.Seq <= 25) ||
            tail.Spans.SelectMany(s => s.Events!).Count() != 7 || tail.NextSeq != null)
            throw new Exception("Trace pagination lost or repeated committed events.");
        var file = (await host.InspectorSpansAsync(new() { RunId = Run, WriteLocalFile = true }, default)).LocalFile!;
        var json = File.ReadAllText(file);
        if (!Path.GetFullPath(file).StartsWith(Path.Combine(profile, "exports") + Path.DirectorySeparatorChar) ||
            json.Contains("Sales!D8") || json.Contains("fixture-model") || json.Contains("scope-") || json.Contains("fixture.invalid") ||
            json.Contains("\"intValue\":\"[REDACTED]\""))
            throw new Exception("The local trace leaked content or privileged metadata.");
        using var doc = JsonDocument.Parse(json);
        var exported = doc.RootElement.GetProperty("resourceSpans")[0].GetProperty("scopeSpans")[0].GetProperty("spans");
        if (exported.GetArrayLength() != spans.Count || exported[0].GetProperty("traceId").GetString()!.Length != 32 ||
            exported[0].GetProperty("spanId").GetString() != spans[0].SpanId)
            throw new Exception("Export does not match the inspector trace.");
    }
}
