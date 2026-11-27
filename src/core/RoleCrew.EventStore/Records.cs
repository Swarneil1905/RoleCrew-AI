using System.Text.Json;

namespace RoleCrew.EventStore;

public sealed record EventActor(string Kind, string? Id);
public sealed record EventData(string EventId, string Type, EventActor Actor, DateTimeOffset At,
    JsonElement Payload, int Version = 1, string? CausationId = null, string? CorrelationId = null);
public sealed record StoredEvent(string RunId, long Seq, EventData Data);
public enum AttemptEffect { ReadOnly, MayWrite }
public enum Reconciliation { AlreadyApplied, Retry, Stop }
public sealed record AttemptLease(string RunId, string TurnId, string LeaseId);
public sealed record Turn(string TurnId, string LeaseId, string Agent, string Preview, DateTimeOffset Expires,
    bool MayWrite, string Status);
public sealed record ThreadMessage(string MessageId, string? TurnId, string? ActorId, string? RecipientsJson,
    string Text, bool Complete);
public sealed record LedgerEntry(string Section, string Value);
public sealed record Usage(string TurnId, long TokensIn, long TokensOut, string? Usd, string PriceStatus);
public sealed record Approval(string ApprovalId, string TurnId, string Kind, string Detail, string? Rule,
    string Status, string? Note, string? AlwaysAllowRuleId);
public sealed record RunSnapshot(string State, long LastSeq, IReadOnlyList<Turn> Turns,
    IReadOnlyList<ThreadMessage> Thread, IReadOnlyList<LedgerEntry> Ledger, IReadOnlyList<Usage> Costs,
    IReadOnlyList<Approval> Approvals);
