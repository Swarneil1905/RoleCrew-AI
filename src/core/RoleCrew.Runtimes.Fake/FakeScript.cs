using System.Text.Json;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace RoleCrew.Runtimes.Fake;

// These DTOs are the fixture format. Compile and validate them once when building the adapter.
internal sealed class FakeScript
{
    public List<List<Step>>? Turns { get; set; }

    internal static IReadOnlyList<List<Step>> Parse(string yaml)
    {
        var parser = new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance)
            .WithDuplicateKeyChecking().Build();
        var turns = parser.Deserialize<FakeScript>(yaml)?.Turns
            ?? throw new FormatException("A fake agent script needs a turns list.");
        foreach (var turn in turns)
        {
            if (turn is null) throw new FormatException("A turn needs a step list.");
            bool reported = false;
            var patches = new HashSet<string>();
            foreach (var step in turn)
            {
                if (step == null) throw new FormatException("Empty script step.");
                step.Validate();
                if (step.Patch?.Id is { } id && !patches.Add(id)) throw new FormatException("Patch ids must be unique in a turn.");
                if (step.Permission?.Proposal is { } cited && !patches.Contains(cited))
                    throw new FormatException("A permission can cite only an earlier patch in the same turn.");
                if (step.Usage != null && reported) throw new FormatException("Only one usage report is allowed per turn.");
                reported |= step.Usage != null;
            }
        }
        return turns;
    }
}

internal sealed class Step
{
    public string? Text { get; set; }
    public int? DelayMs { get; set; }
    public ToolStep? Tool { get; set; }
    public PermissionStep? Permission { get; set; }
    public PatchStep? Patch { get; set; }
    public UsageStep? Usage { get; set; }
    public string? Error { get; set; }

    internal void Validate()
    {
        object?[] actions = [Text, DelayMs, Tool, Permission, Patch, Usage, Error];
        if (actions.Count(a => a != null) != 1) throw new FormatException("A step needs exactly one action.");
        if (DelayMs < 0) throw new FormatException("A delay cannot be negative.");
        if (Error is not (null or "timeout" or "429" or "malformed_tool_call"))
            throw new FormatException("Unknown scripted failure.");
        if (Permission != null && (Permission.Kind == null || !Enum.IsDefined(Permission.Kind.Value) ||
            string.IsNullOrWhiteSpace(Permission.Detail) || Permission.Paths?.Any(string.IsNullOrWhiteSpace) == true))
            throw new FormatException("Invalid permission fixture.");
        if (Usage is { TokensIn: < 0 } or { TokensOut: < 0 } or { Usd: < 0 })
            throw new FormatException("Usage amounts must be nonnegative.");
        Tool?.ParsePayload();
        if (Patch != null && (string.IsNullOrWhiteSpace(Patch.Path) || Patch.Added < 0 || Patch.Removed < 0 ||
            Patch.State is not ("proposed" or "applied" or "rejected")))
            throw new FormatException("Invalid proposed patch.");
    }
}

internal sealed class PatchStep
{
    public string? Path { get; set; }
    public string? Unified { get; set; }
    public int Added { get; set; }
    public int Removed { get; set; }
    // Scripts may record an already applied or rejected change set; the default is a proposal.
    public string State { get; set; } = "proposed";
    // Optional script name a later permission step can cite, like a Codex fileChange item id.
    public string? Id { get; set; }
}

internal sealed class ToolStep
{
    public string? Name { get; set; }
    public string? Args { get; set; }
    public string? Result { get; set; }
    public bool Ok { get; set; } = true;

    internal JsonElement Arguments { get; private set; }
    internal JsonElement? Response { get; private set; }
    internal bool Valid { get; private set; }

    internal void ParsePayload()
    {
        if (string.IsNullOrWhiteSpace(Name) || Args == null) return;
        try
        {
            Arguments = JsonSerializer.Deserialize<JsonElement>(Args);
            Response = Result == null ? null : JsonSerializer.Deserialize<JsonElement>(Result);
            Valid = Arguments.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException) { Valid = false; } // Malformed provider output is a scripted runtime failure.
    }
}

internal sealed class PermissionStep
{
    public PermissionKind? Kind { get; set; }
    public string? Detail { get; set; }
    public string[]? Paths { get; set; }
    // The Id of an earlier patch step in the same turn that this permission asks about.
    public string? Proposal { get; set; }
}

internal sealed class UsageStep
{
    public int? TokensIn { get; set; }
    public int? TokensOut { get; set; }
    public decimal? Usd { get; set; }
    public string? Model { get; set; }
}
