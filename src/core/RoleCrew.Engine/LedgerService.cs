using System.Text.Json;
using RoleCrew.EventStore;

namespace RoleCrew.Engine;

public sealed record LedgerStep(string Id, string Status);
public sealed record ProgressLedger(IReadOnlyList<LedgerStep> Steps, int StallCount, int Replans, string? NextSpeaker);
public sealed record RunLedger(string Goal, IReadOnlyList<string> Facts, IReadOnlyList<string> Plan,
    IReadOnlyList<string> Decisions, ProgressLedger Progress);
public enum StallAction { None, Replan, AskHuman }

// Task ledger (goal, facts, plan, decisions) and progress ledger, both stored only as
// rolecrew.ledger.updated events so a restart or projection rebuild yields the same state.
public sealed class LedgerService(SqliteEventStore store)
{
    public const int StallLimit = 3;
    private static readonly ProgressLedger Empty = new([], 0, 0, null);
    private static readonly EventActor Actor = new("system", "ledger");
    private readonly object gate = new();

    public void SetGoal(string run, string goal) => Write(run, "goal", "set", goal);
    public void AddFact(string run, string fact) => Write(run, "facts", "append", fact);
    public void AddDecision(string run, string decision) => Write(run, "decisions", "append", decision);

    public void SetPlan(string run, IEnumerable<string> steps)
    {
        // One batch keeps the plan replace atomic: a crash cannot leave a half-written plan.
        var items = steps.ToArray();
        lock (gate)
        {
            var seq = store.LastSequence(run);
            var events = items.Length == 0 ? [Event("plan", "set", "")]
                : items.Select((s, i) => Event("plan", i == 0 ? "set" : "append", s)).ToArray();
            store.Append(run, seq, events);
        }
    }

    public void SetStep(string run, string stepId, string status) =>
        Update(run, p => p with { Steps = p.Steps.Where(s => s.Id != stepId).Append(new(stepId, status)).ToArray() });

    public void SetNextSpeaker(string run, string agentId) => Update(run, p => p with { NextSpeaker = agentId });

    public RunLedger Read(string run) => Build(store.Snapshot(run).Ledger);

    // Call once per round. A round that did not advance counts as a stall; the third stall
    // re-plans once, and the next one asks the owner (ask_human) through the approval journal.
    public StallAction RecordRound(string run, bool advanced, AttemptLease? lease = null)
    {
        StallAction action = StallAction.None;
        Update(run, p =>
        {
            if (advanced) return p with { StallCount = 0 };
            if (p.StallCount + 1 < StallLimit) return p with { StallCount = p.StallCount + 1 };
            action = p.Replans == 0 ? StallAction.Replan : StallAction.AskHuman;
            return p with { StallCount = 0, Replans = p.Replans == 0 ? 1 : 0 };
        }, extra: () => action switch
        {
            StallAction.Replan => Event("decisions", "append", "Stalled 3 rounds in a row; re-plan before the next step."),
            StallAction.AskHuman => Event("decisions", "append", "Still stalled after re-planning; asked the owner."),
            _ => null
        });
        if (action == StallAction.AskHuman && lease != null)
            store.RequestRuntimeApproval(lease, JsonSerializer.SerializeToElement(new
            {
                approvalId = Guid.NewGuid().ToString("N"), turnId = lease.TurnId, agentId = (string?)null,
                previewId = (string?)null, kind = "ask_human", files = Array.Empty<string>(), estUsd = (string?)null,
                detail = "The crew has stalled after re-planning. Tell it how to continue.",
                rule = "The crew cannot make progress without you."
            }));
        return action;
    }

    private void Update(string run, Func<ProgressLedger, ProgressLedger> change, Func<EventData?>? extra = null)
    {
        lock (gate)
        {
            var snapshot = store.Snapshot(run);
            var next = change(Build(snapshot.Ledger).Progress);
            var events = new List<EventData> { Event("progress", "set", JsonSerializer.Serialize(next)) };
            if (extra?.Invoke() is { } more) events.Add(more);
            store.Append(run, snapshot.LastSeq, events.ToArray());
        }
    }

    private void Write(string run, string section, string op, string value)
    {
        lock (gate) store.Append(run, store.LastSequence(run), Event(section, op, value));
    }

    private static EventData Event(string section, string op, string value) =>
        new(Guid.NewGuid().ToString("N"), "rolecrew.ledger.updated", Actor, DateTimeOffset.UtcNow,
            JsonSerializer.SerializeToElement(new { section, op, value }));

    private static RunLedger Build(IReadOnlyList<LedgerEntry> rows)
    {
        List<string> Section(string name) => rows.Where(r => r.Section == name).Select(r => r.Value).ToList();
        var progress = rows.LastOrDefault(r => r.Section == "progress");
        return new(Section("goal").LastOrDefault() ?? "", Section("facts"), Section("plan").Where(s => s != "").ToList(),
            Section("decisions"), progress == null ? Empty : JsonSerializer.Deserialize<ProgressLedger>(progress.Value) ?? Empty);
    }
}
