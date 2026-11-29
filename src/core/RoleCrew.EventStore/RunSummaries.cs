using System.Globalization;
using System.Text.Json;

namespace RoleCrew.EventStore;

public sealed record SummaryAgent(string AgentId, string Name, string Runtime, string Kind, string State, bool Writes);
public sealed record RunSummaryRecord(string RunId, string CrewId, string Goal, string State, long LastSeq,
    string CrewName, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string? SpentUsd, string? BudgetUsd,
    int PendingApprovals, string? WorktreeBranch, IReadOnlyList<SummaryAgent> Agents, int? Round, IReadOnlyList<LedgerEntry> Steps);

public sealed partial class SqliteEventStore
{
    private const string SummarySql = """
        SELECT r.run_id,r.state,r.last_seq,e.payload,e.ts,tail.ts,
          (SELECT json_extract(w.payload,'$.branch') FROM events w WHERE w.run_id=r.run_id
             AND w.type='rolecrew.workspace.lease_granted' ORDER BY w.seq DESC LIMIT 1)
        FROM runs r JOIN events e ON e.run_id=r.run_id AND e.seq=1
        JOIN events tail ON tail.run_id=r.run_id AND tail.seq=r.last_seq
        """;

    private sealed record SummaryHead(string Run, string State, long LastSeq, JsonElement Created,
        DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string? Branch);

    private static IReadOnlyList<RunSummaryRecord> ReadSummaries(DbSession db, string? run)
    {
        var heads = db.Query(SummarySql + (run == null ? " ORDER BY e.ts DESC,r.run_id" : " WHERE r.run_id=$p0"),
            r => new SummaryHead(r.GetString(0), r.GetString(1), r.GetInt64(2), JsonSerializer.Deserialize<JsonElement>(r.GetString(3)),
                r.GetDateTimeOffset(4), r.GetDateTimeOffset(5), DbSession.Optional(r,6)), run == null ? [] : [run]);
        var approvals = PendingEntries(db, run).ToLookup(entry => entry.RunId);
        return heads.Select(h => Summarize(db, h, approvals[h.Run].ToArray())).ToArray();
    }

    private static RunSummaryRecord Summarize(DbSession db, SummaryHead h, InboxEntry[] approvals)
    {
        var created = h.Created;
        string? Field(string key) => created.TryGetProperty(key, out var value) ? value.GetString() : null;
        var crew = Field("crewId")!;
        var turns = db.Query("""
            SELECT t.agent,t.status,t.turn_id FROM turns t JOIN events e ON e.event_id=t.lease_id
            WHERE t.run_id=$p0 ORDER BY e.seq
            """, r => (Agent: r.GetString(0), Status: r.GetString(1), Id: r.GetString(2)), h.Run);
        var costs = db.Query("SELECT turn,usd,price_status FROM costs WHERE run_id=$p0", r =>
            (Turn:r.GetString(0), Usd:DbSession.Optional(r,1), Known:r.GetString(2) == "known"), h.Run);
        var pricedTurns = costs.Select(c => c.Turn).ToHashSet();
        var completeCosts = costs.Count > 0 && costs.All(c => c.Known && c.Usd != null)
            && turns.Where(t => t.Status == "completed").All(t => pricedTurns.Contains(t.Id));
        var spend = completeCosts ? costs.Sum(c => decimal.Parse(c.Usd!, CultureInfo.InvariantCulture))
            .ToString(CultureInfo.InvariantCulture) : null;
        var members = new Dictionary<string, bool?>(StringComparer.Ordinal);
        void AddMember(JsonElement member) => members[member.GetProperty("agentId").GetString()!] =
            member.TryGetProperty("writes", out var write) && write.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? write.GetBoolean() : null;
        if (created.TryGetProperty("lead", out var lead) && lead.ValueKind == JsonValueKind.Object) AddMember(lead);
        if (created.TryGetProperty("workers", out var workers) && workers.ValueKind == JsonValueKind.Array)
            foreach (var worker in workers.EnumerateArray()) AddMember(worker);
        foreach (var turn in turns) members.TryAdd(turn.Agent, null);
        if (members.Count == 0 && crew.StartsWith("ollama:", StringComparison.Ordinal)) members.Add("assistant", null);
        var waiting = approvals.Select(e => e.Request is { } p && p.TryGetProperty("agentId", out var id) ? id.GetString() : null).ToHashSet();
        var recordedWriters = db.Query("""
            SELECT DISTINCT json_extract(payload,'$.agentId') FROM events
            WHERE run_id=$p0 AND type='rolecrew.workspace.lease_granted'
            """, r => r.GetString(0), h.Run).ToHashSet();
        foreach (var writer in recordedWriters) members.TryAdd(writer, null);
        // DISTINCT agents may dispatch through different providers. Select only metadata from each latest preview.
        var providers = db.Query("""
            SELECT agent,provider FROM (
                SELECT json_extract(payload,'$.agentId') AS agent,json_extract(payload,'$.provider') AS provider,
                    ROW_NUMBER() OVER (PARTITION BY json_extract(payload,'$.agentId') ORDER BY seq DESC) AS position
                FROM events WHERE run_id=$p0 AND type='rolecrew.dispatch.previewed'
            ) WHERE position=1
            """, r => (Agent:r.GetString(0), Runtime:r.GetString(1)), h.Run).ToDictionary(x => x.Agent,x => x.Runtime);
        foreach (var agent in providers.Keys) members.TryAdd(agent, null);
        var rosterRuntime = crew.StartsWith("ollama:", StringComparison.Ordinal) || lead.ValueKind == JsonValueKind.Object ? "ollama" : "unknown";
        var turnsByAgent = turns.ToLookup(t => t.Agent);
        var agents = members.Select(m => {
            var history = turnsByAgent[m.Key];
            var runtime = providers.GetValueOrDefault(m.Key, rosterRuntime);
            var kind = runtime switch { "unknown" => "unknown", "acp" or "codex" => "cli", _ => "model" };
            var status = waiting.Contains(m.Key) ? "awaiting_approval"
                : history.Any(t => t.Status == "active") ? "running" : history.LastOrDefault().Status ?? "idle";
            // Older rosters omitted access. Only a recorded workspace writer lease proves that role.
            return new SummaryAgent(m.Key, m.Key, runtime, kind, status,
                m.Value ?? recordedWriters.Contains(m.Key));
        }).ToArray();
        int? round = null;
        if (Field("speakerSelection") != null && agents.Length > 0)
        {
            var complete = turns.Count(t => t.Status == "completed");
            var terminal = h.State is "completed" or "failed" or "cancelled";
            round = Math.Max(1, (complete + (terminal ? agents.Length - 1 : agents.Length)) / agents.Length);
        }
        var steps = db.Query("SELECT section,value FROM ledger WHERE run_id=$p0 AND section IN ('plan','progress') ORDER BY seq",
            r => new LedgerEntry(r.GetString(0),r.GetString(1)), h.Run);
        return new(h.Run, crew, Field("goal")!, h.State, h.LastSeq, Field("crewFile") ?? crew,
            h.CreatedAt, h.UpdatedAt, spend, Field("budgetUsd"), approvals.Length, h.Branch, agents, round, steps);
    }

    public string RunState(string run) => Transaction(false, db => State(db, run));

    public RunSummaryRecord RunSummary(string run) => Transaction(false, db => ReadSummaries(db, run).SingleOrDefault()
        ?? throw new InvalidOperationException("Unknown run."));
    public IReadOnlyList<RunSummaryRecord> RunSummaries() => Transaction(false, db => ReadSummaries(db, null));
}
