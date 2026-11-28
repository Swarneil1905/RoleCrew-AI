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
        Update(run, p => p with { Steps = p.Steps.Any(s => s.Id == stepId)
        ? p.Steps.Select(s => s.Id == stepId ? s with { Status = status } : s).ToArray()
        : p.Steps.Append(new(stepId, status)).ToArray() });

    public void SetNextSpeaker(string run, string agentId) => Update(run, p => p with { NextSpeaker = agentId });

    public RunLedger Read(string run) => Build(store.Snapshot(run).Ledger);

    // Call once per round. A round that did not advance is a stall; progress resets the count.
    // Every third stall alternates: the first re-plans (Replan), the next asks the owner
    // (AskHuman) and clears the alternation, so the cycle is Replan, AskHuman, Replan, ...
    // AskHuman needs the coordinator's lease. The approval is requested BEFORE the ledger
    // update, and a refused request (no lease, run not running, approval already pending)
    // throws with the ledger untouched, so a stall is never lost. A crash between the two
    // writes leaves a pending approval and an unreset count, which re-escalates later.
    public StallAction RecordRound(string run, bool advanced, AttemptLease? lease = null)
    {
        lock (gate)
        {
            var p = Build(store.Snapshot(run).Ledger).Progress;
            var stall = !advanced && p.StallCount + 1 >= StallLimit;
            var action = !stall ? StallAction.None : p.Replans == 0 ? StallAction.Replan : StallAction.AskHuman;
            if (action == StallAction.AskHuman)
            {
                if (lease == null || lease.RunId != run) throw new InvalidOperationException("Asking the owner needs the coordinator's attempt lease.");
                store.RequestRuntimeApproval(lease, JsonSerializer.SerializeToElement(new
                {
                    approvalId = Guid.NewGuid().ToString("N"), turnId = lease.TurnId, agentId = (string?)null,
                    previewId = (string?)null, kind = "ask_human", files = Array.Empty<string>(), estUsd = (string?)null,
                    detail = "The crew has stalled after re-planning. Tell it how to continue.",
                    rule = "The crew cannot make progress without you."
                }));
            }
            Update(run, q => advanced ? q with { StallCount = 0 }
                : action == StallAction.None ? q with { StallCount = q.StallCount + 1 }
                : q with { StallCount = 0, Replans = action == StallAction.Replan ? 1 : 0 },
                () => action switch
                {
                    StallAction.Replan => Event("decisions", "append", "Stalled 3 rounds in a row; re-plan before the next step."),
                    StallAction.AskHuman => Event("decisions", "append", "Still stalled after re-planning; asked the owner."),
                    _ => null
                });
            return action;
        }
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
