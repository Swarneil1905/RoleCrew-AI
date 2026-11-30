using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using RoleCrew.EventStore;

namespace RoleCrew.Engine;

public enum StepStatus { Pending, Working, Done, Blocked }
public sealed record PlanItem(string Id, string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Owner = null);
public sealed record LedgerStep(string Id, StepStatus Status);
// The one progress record. Stall, replan and mark counters belong to the service; callers cannot set them.
public sealed record ProgressLedger(IReadOnlyList<LedgerStep> Steps, int StallCount, int Replans, string? NextSpeaker, string? Mark);
public sealed record RunLedger(string Goal, IReadOnlyList<string> Facts, IReadOnlyList<PlanItem> Plan,
    IReadOnlyList<string> Decisions, ProgressLedger Progress);
public enum StallAction { None, Replan, AskHuman }

/// <summary>Thrown for a ledger update that breaks the contract. The message says how to fix it.</summary>
public sealed class LedgerValidationException(string message) : ArgumentException(message);

// Task ledger (goal, facts, plan, decisions) and progress ledger, both stored only as
// rolecrew.ledger.updated events so a restart or projection rebuild yields the same state.
public sealed partial class LedgerService(SqliteEventStore store, TimeProvider? clock = null, Func<string>? nextId = null)
{
    public const int StallLimit = 3;
    private const int MaxText = 10_000;
    private static readonly ProgressLedger Empty = new([], 0, 0, null, null);
    // Entries the service records on its own (stall decisions, round marks). Older journals stamped every write,
    // including agents' update_ledger calls, as system/ledger, so that actor no longer says who wrote an entry.
    private static readonly EventActor Actor = new("system", "rolecrew");
    // Set only for the synchronous duration of one agent update (inside gate), so Write and Event stamp that agent.
    [ThreadStatic] private static (AttemptLease Lease, string Agent)? caller;
    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) } };
    private static readonly string[] Sections = ["goal", "facts", "plan", "decisions", "progress"];
    private readonly object gate = new();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z")] private static partial Regex IdPattern();

    public void SetGoal(string run, string goal) => ApplyUpdate(run, "goal", "set", goal);
    public void AddFact(string run, string fact) => ApplyUpdate(run, "facts", "append", fact);
    public void AddDecision(string run, string decision) => ApplyUpdate(run, "decisions", "append", decision);
    public void SetPlan(string run, IEnumerable<PlanItem> items) => ApplyUpdate(run, "plan", "set", JsonSerializer.Serialize(items, Wire));
    public void SetStep(string run, string stepId, StepStatus status) =>
        ApplyUpdate(run, "progress", "set", JsonSerializer.Serialize(new ProgressUpdate(stepId, status, null), Wire));
    public void SetNextSpeaker(string run, string agentId) =>
        ApplyUpdate(run, "progress", "set", JsonSerializer.Serialize(new ProgressUpdate(null, null, agentId), Wire));

    private sealed record ProgressUpdate(string? StepId, StepStatus? Status, string? NextSpeaker);

    /// <summary>
    /// The one validated write path (the update_ledger tool calls it). Wire shape per section:
    /// goal set text; facts and decisions append or remove text; plan set a JSON array of items with id, text and optional owner,
    /// append one {id,text}, or remove by item id; progress set {stepId,status} and/or {nextSpeaker}.
    /// Anything else throws <see cref="LedgerValidationException"/> with the ledger untouched.
    /// </summary>
    public RunLedger ApplyUpdate(string run, string section, string op, string value) => ApplyUpdate(run, section, op, value, null, null);

    /// <summary>An update from an authenticated agent: its events carry that agent as actor and are fenced by its turn.</summary>
    public RunLedger ApplyUpdate(string run, string section, string op, string value, AttemptLease? lease, string? agentId)
    {
        if ((lease == null) != (agentId == null) || (lease != null && lease.RunId != run))
            throw new ArgumentException("An agent update needs that agent's lease for this run.");
        var previous = caller;
        caller = lease == null ? null : (lease, agentId!);
        try { return Apply(run, section, op, value); }
        finally { caller = previous; }
    }

    private RunLedger Apply(string run, string section, string op, string value)
    {
        if (!Sections.Contains(section)) throw new LedgerValidationException($"Unknown ledger section '{section}'. Use goal, facts, plan, decisions or progress.");
        if (op is not ("set" or "append" or "remove")) throw new LedgerValidationException("Use set, append or remove.");
        lock (gate)
        {
            var current = Read(run);
            switch (section)
            {
                case "goal":
                    Only(op, "set"); Write(run, Event("goal", "set", Text(value)));
                    break;
                case "facts" or "decisions":
                    if (op == "set") throw new LedgerValidationException($"{section} take append or remove.");
                    Write(run, Event(section, op, Text(value)));
                    break;
                case "plan":
                    ApplyPlan(run, op, value, current);
                    break;
                default:
                    Only(op, "set");
                    var next = MergeProgress(current, ParseUpdate(value));
                    Write(run, Event("progress", "set", JsonSerializer.Serialize(next, Wire)));
                    break;
            }
            return Read(run);
        }
    }

    private void ApplyPlan(string run, string op, string value, RunLedger current)
    {
        if (op == "remove")
        {
            var item = current.Plan.FirstOrDefault(p => p.Id == value) ?? throw new LedgerValidationException($"No plan item '{value}'.");
            Write(run, Event("plan", "remove", Canon(item)));
        }
        else if (op == "append")
        {
            var item = ParseItem(value);
            if (current.Plan.Any(p => p.Id == item.Id)) throw new LedgerValidationException($"Plan item '{item.Id}' already exists.");
            Write(run, Event("plan", "append", Canon(item)));
        }
        else
        {
            PlanItem[]? items;
            try { items = JsonSerializer.Deserialize<PlanItem[]>(value, Wire); }
            catch (JsonException) { throw new LedgerValidationException("The plan must be a JSON array of {\"id\",\"text\"} items."); }
            if (items == null) throw new LedgerValidationException("The plan must be a JSON array of {\"id\",\"text\"} items.");
            foreach (var item in items) Check(item);
            if (items.Select(i => i.Id).Distinct().Count() != items.Length) throw new LedgerValidationException("Plan item ids must be unique.");
            Write(run, items.Length == 0 ? [Event("plan", "set", "")]
                : items.Select((item, i) => Event("plan", i == 0 ? "set" : "append", Canon(item))).ToArray());
        }
    }

    private static PlanItem ParseItem(string value)
    {
        PlanItem? item;
        try { item = JsonSerializer.Deserialize<PlanItem>(value, Wire); }
        catch (JsonException) { throw new LedgerValidationException("A plan item is JSON like {\"id\":\"collect\",\"text\":\"Collect the data\"}."); }
        return Check(item ?? throw new LedgerValidationException("A plan item is JSON like {\"id\":\"collect\",\"text\":\"Collect the data\"}."));
    }

    private static PlanItem Check(PlanItem item)
    {
        if (item?.Id == null || !IdPattern().IsMatch(item.Id)) throw new LedgerValidationException("Plan item ids use letters, digits, dot, dash or underscore (up to 64).");
        if (item.Owner != null && !IdPattern().IsMatch(item.Owner))
            throw new LedgerValidationException("Use an agent id for the plan item owner.");
        Text(item.Text);
        return item;
    }

    private static string Canon(PlanItem item) => JsonSerializer.Serialize(item, Wire);

    private static ProgressUpdate ParseUpdate(string value)
    {
        const string Shape = "Progress updates are JSON like {\"stepId\":\"collect\",\"status\":\"done\"} or {\"nextSpeaker\":\"analyst\"}; status is pending, working, done or blocked.";
        ProgressUpdate? update;
        try { update = JsonSerializer.Deserialize<ProgressUpdate>(value, new JsonSerializerOptions(Wire) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow }); }
        catch (JsonException) { throw new LedgerValidationException(Shape); }
        if (update == null || (update.StepId == null) != (update.Status == null) || (update.StepId == null && update.NextSpeaker == null))
            throw new LedgerValidationException(Shape);
        if (update.NextSpeaker != null && !IdPattern().IsMatch(update.NextSpeaker)) throw new LedgerValidationException("nextSpeaker must be an agent id.");
        return update;
    }

    private static ProgressLedger MergeProgress(RunLedger current, ProgressUpdate update)
    {
        var p = current.Progress;
        if (update.StepId != null)
        {
            if (current.Plan.All(i => i.Id != update.StepId)) throw new LedgerValidationException($"'{update.StepId}' is not in the plan. Add it to the plan first.");
            var step = new LedgerStep(update.StepId, update.Status!.Value);
            p = p with { Steps = p.Steps.Any(s => s.Id == step.Id) ? p.Steps.Select(s => s.Id == step.Id ? step : s).ToArray() : p.Steps.Append(step).ToArray() };
        }
        return update.NextSpeaker == null ? p : p with { NextSpeaker = update.NextSpeaker };
    }

    private static string Text(string value) =>
        string.IsNullOrWhiteSpace(value) || value.Length > MaxText ? throw new LedgerValidationException($"Enter text of 1 to {MaxText} characters.") : value;

    private static void Only(string op, string allowed)
    {
        if (op != allowed) throw new LedgerValidationException($"This section only takes {allowed}.");
    }

    public RunLedger Read(string run)
    {
        var ledger = Build(store.Snapshot(run).Ledger);
        return ledger.Goal.Length == 0 ? ledger with { Goal = store.RunCreated(run).GetProperty("goal").GetString()! } : ledger;
    }

    /// <summary>True while the plan has an item whose step is not done. A run without a plan has no rounds.</summary>
    public bool IsActive(string run)
    {
        var l = Read(run);
        return l.Plan.Any(p => !l.Progress.Steps.Any(s => s.Id == p.Id && s.Status == StepStatus.Done));
    }

    /// <summary>
    /// A round advanced when the fingerprint moved since the round began: any plan item or step status
    /// changed, a handoff completed, or an artifact was recorded.
    /// </summary>
    public bool Advanced(string run) => Fingerprint(run) != Read(run).Progress.Mark;

    // Called as a lead turn starts, so the next Advanced compares against this point.
    public void BeginRound(string run)
    {
        lock (gate)
        {
            var p = Read(run).Progress;
            var mark = Fingerprint(run);
            if (p.Mark != mark) Write(run, Event("progress", "set", JsonSerializer.Serialize(p with { Mark = mark }, Wire)));
        }
    }

    private string Fingerprint(string run)
    {
        var l = Read(run);
        var events = store.Read(run);
        var text = JsonSerializer.Serialize(new { l.Plan, l.Progress.Steps,
            handoffs = events.Count(e => e.Data.Type == "rolecrew.handoff.completed" && e.Data.Payload.GetProperty("status").GetString() == "completed"),
            artifacts = events.Count(e => e.Data.Type == "rolecrew.artifact.recorded") });
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }

    /// <summary>The next lead turn's input: goal, plan with status, then the note.</summary>
    public string Brief(string run, string note)
    {
        var l = Read(run);
        var lines = l.Plan.Select(p => $"- {p.Id}: {p.Text}{(p.Owner == null ? "" : $" (owner: {p.Owner})")} [{l.Progress.Steps.FirstOrDefault(s => s.Id == p.Id)?.Status.ToString().ToLowerInvariant() ?? "pending"}]");
        return $"Goal: {l.Goal}\nPlan:\n{string.Join('\n', lines)}\nFacts:\n{string.Join('\n', l.Facts)}\nDecisions:\n{string.Join('\n', l.Decisions)}\n\n{note}";
    }

    // Call once per round. A round that did not advance is a stall; progress resets the count.
    // Every third stall alternates: the first re-plans (Replan), the next asks the owner
    // (AskHuman) and clears the alternation, so the cycle is Replan, AskHuman, Replan, ...
    // On escalation the store publishes the question and resets the counter in the same transaction.
    public StallAction RecordRound(string run, bool advanced, Func<JsonElement>? ask = null)
    {
        lock (gate)
        {
            var p = Read(run).Progress;
            var hit = !advanced && p.StallCount + 1 >= StallLimit;
            var action = !hit ? StallAction.None : p.Replans == 0 ? StallAction.Replan : StallAction.AskHuman;
            var next = p with
            {
                Mark = Fingerprint(run),
                StallCount = advanced ? 0 : action == StallAction.None ? p.StallCount + 1 : 0,
                Replans = action == StallAction.Replan ? 1 : action == StallAction.AskHuman ? 0 : p.Replans
            };
            var events = new List<EventData> { Event("progress", "set", JsonSerializer.Serialize(next, Wire)) };
            if (action == StallAction.Replan) events.Add(Event("decisions", "append", "Stalled 3 rounds in a row; re-plan before the next step."));
            if (action == StallAction.AskHuman) events.Add(Event("decisions", "append", "Still stalled after re-planning; asked the owner."));
            if (action == StallAction.AskHuman)
            {
                if (ask == null) throw new InvalidOperationException("Asking the owner needs an ask route.");
                store.RequestOwnerQuestion(run, ask(), events.ToArray());
            }
            else Write(run, events.ToArray());
            return action;
        }
    }

    private void Write(string run, params EventData[] events)
    {
        if (caller is { } by) store.AppendTurn(by.Lease, store.LastSequence(run), events);
        else store.Append(run, store.LastSequence(run), events);
    }

    private EventData Event(string section, string op, string value) =>
        new(nextId?.Invoke() ?? Guid.NewGuid().ToString("N"), "rolecrew.ledger.updated",
            caller is { } by ? new EventActor("agent", by.Agent) : Actor, (clock ?? TimeProvider.System).GetUtcNow(),
            JsonSerializer.SerializeToElement(new { section, op, value }), CausationId: caller?.Lease.LeaseId);

    internal static string StepLabel(RunSummaryRecord summary)
    {
        if (summary.Round is { } round) return $"Round {round}";
        var ledger = Build(summary.Steps);
        if (ledger.Plan.Count == 0) return "";
        var done = ledger.Progress.Steps.Where(s => s.Status == StepStatus.Done).Select(s => s.Id).ToHashSet();
        return $"{ledger.Plan.Count(p => done.Contains(p.Id))} of {ledger.Plan.Count}";
    }

    private static RunLedger Build(IReadOnlyList<LedgerEntry> rows)
    {
        List<string> Section(string name) => rows.Where(r => r.Section == name).Select(r => r.Value).ToList();
        var plan = Section("plan").Select(v => { try { return JsonSerializer.Deserialize<PlanItem>(v, Wire); } catch (JsonException) { return null; } })
            .Where(i => i?.Id != null && i.Text != null).Select(i => i!).ToList();
        // The last progress row that parses as the typed record wins; plain-text rows are ignored.
        ProgressLedger? progress = null;
        foreach (var row in rows.Where(r => r.Section == "progress").Reverse())
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<ProgressLedger>(row.Value, Wire);
                if (parsed?.Steps != null && parsed.StallCount >= 0 && parsed.Replans >= 0) { progress = parsed; break; }
            }
            catch (JsonException) { }
        }
        return new(Section("goal").LastOrDefault() ?? "", Section("facts"), plan, Section("decisions"), progress ?? Empty);
    }
}
