using System.Globalization;
using System.Text.Json;

namespace RoleCrew.EventStore;

public sealed record SummaryAgent(string AgentId, string Name, string Runtime, string Kind, string State, bool Writes)
{
    // The model the crew assigned to this agent, or the model of its latest dispatch when the roster did not record one.
    public string? Model { get; init; }
}
public sealed record AppliedChange(string Path, string? Branch);
public sealed record RunSummaryRecord(string RunId, string CrewId, string Goal, string State, long LastSeq,
    string CrewName, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string? SpentUsd, string? BudgetUsd,
    int PendingApprovals, string? WorktreeBranch, IReadOnlyList<SummaryAgent> Agents, int? Round, IReadOnlyList<LedgerEntry> Steps,
    string? EndReason = null, string? EndDetail = null, string? Workspace = null, string? CrewFile = null, int? MaxRounds = null, long? MaxTokens = null)
{
    public IReadOnlyList<AppliedChange> AppliedChanges { get; init; } = [];
    public bool PlainFolder { get; init; }
    public string? ReplyIssue { get; init; }
}

public sealed partial class SqliteEventStore
{
    // A runtime can emit one event per file in a proposal. A later rejected proposal
    // for the same path does not undo an earlier approved commit. Match the writer's own lease.
    private static IReadOnlyList<AppliedChange> AppliedChanges(DbSession db, string run) => db.Query("""
        WITH revisions AS (
          SELECT e.seq,e.actor_id,json_extract(e.payload,'$.state') AS status,json_extract(f.value,'$.path') AS path,
            row_number() OVER (PARTITION BY e.actor_id,coalesce(json_extract(e.payload,'$.proposalId'),e.seq),
              json_extract(f.value,'$.path') ORDER BY e.seq DESC) AS revision
          FROM events e, json_each(e.payload,'$.files') f WHERE e.run_id=$p0 AND e.type='rolecrew.workspace.diff_updated'
        )
        SELECT DISTINCT d.path,
          (SELECT json_extract(w.payload,'$.branch') FROM events w
           WHERE w.run_id=$p0 AND w.type='rolecrew.workspace.lease_granted' AND w.seq<=d.seq
             AND json_extract(w.payload,'$.agentId')=d.actor_id ORDER BY w.seq DESC LIMIT 1)
        FROM revisions d WHERE d.revision=1 AND d.status='applied'
        ORDER BY 2,1
        """, r => new AppliedChange(r.GetString(0), DbSession.Optional(r, 1)), run);

    private const string SummarySql = """
        SELECT r.run_id,r.state,r.last_seq,e.payload,e.ts,tail.ts,
          (SELECT json_extract(w.payload,'$.branch') FROM events w WHERE w.run_id=r.run_id
             AND w.type='rolecrew.workspace.lease_granted' ORDER BY w.seq DESC LIMIT 1),
          (SELECT json_extract(x.payload,'$.reason') FROM events x WHERE x.run_id=r.run_id
             AND x.type='rolecrew.run.ended' ORDER BY x.seq DESC LIMIT 1),
          (SELECT json_extract(x.payload,'$.detail') FROM events x WHERE x.run_id=r.run_id
             AND x.type='rolecrew.run.ended' ORDER BY x.seq DESC LIMIT 1)
        FROM runs r JOIN events e ON e.run_id=r.run_id AND e.seq=1 AND r.run_id<>'profile'
        JOIN events tail ON tail.run_id=r.run_id AND tail.seq=r.last_seq
        """;

    private sealed record SummaryHead(string Run, string State, long LastSeq, JsonElement Created,
        DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string? Branch, string? EndReason, string? EndDetail);

    private static IReadOnlyList<RunSummaryRecord> ReadSummaries(DbSession db, string? run)
    {
        var heads = db.Query(SummarySql + (run == null ? " ORDER BY e.ts DESC,r.run_id" : " WHERE r.run_id=$p0"),
            r => new SummaryHead(r.GetString(0), r.GetString(1), r.GetInt64(2), JsonSerializer.Deserialize<JsonElement>(r.GetString(3)),
                r.GetDateTimeOffset(4), r.GetDateTimeOffset(5), DbSession.Optional(r,6), DbSession.Optional(r,7), DbSession.Optional(r,8)), run == null ? [] : [run]);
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
        // A retry reuses its turn ID but gets a fresh attempt. Match receipts by the committed sequence
        // interval to support older receipts that did not record their lease as a causation ID.
        var completeCosts = costs.Count > 0 && costs.All(c => c.Known && c.Usd != null) && db.Scalar("""
            WITH attempts AS (
              SELECT seq,json_extract(payload,'$.turnId') AS turn,
                     lead(seq) OVER (PARTITION BY json_extract(payload,'$.turnId') ORDER BY seq) AS next_start
              FROM events WHERE run_id=$p0 AND type='turn.started'
            )
            SELECT 1 FROM attempts a WHERE NOT EXISTS (
              SELECT 1 FROM costs c WHERE c.run_id=$p0 AND c.turn=a.turn AND c.seq>a.seq
                AND (a.next_start IS NULL OR c.seq<a.next_start)
            ) LIMIT 1
            """, h.Run) == null;
        var spend = completeCosts ? costs.Sum(c => decimal.Parse(c.Usd!, CultureInfo.InvariantCulture))
            .ToString(CultureInfo.InvariantCulture) : null;
        var members = new Dictionary<string, bool?>(StringComparer.Ordinal);
        var assigned = new Dictionary<string, string>(StringComparer.Ordinal);
        void AddMember(JsonElement member)
        {
            var id = member.GetProperty("agentId").GetString()!;
            members[id] = member.TryGetProperty("writes", out var write) && write.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? write.GetBoolean() : null;
            if (member.TryGetProperty("model", out var model) && model.ValueKind == JsonValueKind.String && model.GetString() is { Length: > 0 } name)
                assigned[id] = name;
        }
        if (created.TryGetProperty("lead", out var lead) && lead.ValueKind == JsonValueKind.Object) AddMember(lead);
        if (created.TryGetProperty("workers", out var workers) && workers.ValueKind == JsonValueKind.Array)
            foreach (var worker in workers.EnumerateArray()) AddMember(worker);
        foreach (var turn in turns) members.TryAdd(turn.Agent, null);
        if (members.Count == 0 && crew.StartsWith("ollama:", StringComparison.Ordinal)) members.Add("assistant", null);
        var waiting = approvals.Select(e => e.AgentId).ToHashSet();
        var recordedWriters = db.Query("""
            SELECT DISTINCT json_extract(payload,'$.agentId') FROM events
            WHERE run_id=$p0 AND type='rolecrew.workspace.lease_granted'
            """, r => r.GetString(0), h.Run).ToHashSet();
        foreach (var writer in recordedWriters) members.TryAdd(writer, null);
        // DISTINCT agents may dispatch through different providers. Select only metadata from each latest preview.
        var providers = db.Query("""
            SELECT agent,provider,model FROM (
                SELECT json_extract(payload,'$.agentId') AS agent,json_extract(payload,'$.provider') AS provider,
                    json_extract(payload,'$.model') AS model,
                    ROW_NUMBER() OVER (PARTITION BY json_extract(payload,'$.agentId') ORDER BY seq DESC) AS position
                FROM events WHERE run_id=$p0 AND type='rolecrew.dispatch.previewed'
            ) WHERE position=1
            """, r => (Agent:r.GetString(0), Runtime:r.GetString(1), Model:DbSession.Optional(r,2)), h.Run).ToDictionary(x => x.Agent);
        foreach (var agent in providers.Keys) members.TryAdd(agent, null);
        var rosterRuntime = crew.StartsWith("ollama:", StringComparison.Ordinal) || lead.ValueKind == JsonValueKind.Object ? "ollama" : "unknown";
        var turnsByAgent = turns.ToLookup(t => t.Agent);
        var agents = members.Select(m => {
            var history = turnsByAgent[m.Key];
            var dispatched = providers.GetValueOrDefault(m.Key);
            var runtime = dispatched.Runtime ?? rosterRuntime;
            var kind = runtime switch { "unknown" => "unknown", "acp" or "codex" => "cli", _ => "model" };
            var status = waiting.Contains(m.Key) ? "awaiting_approval"
                : history.Any(t => t.Status == "active") ? "running" : history.LastOrDefault().Status ?? "idle";
            // Older rosters omitted access. Only a recorded workspace writer lease proves that role.
            return new SummaryAgent(m.Key, m.Key, runtime, kind, status,
                m.Value ?? recordedWriters.Contains(m.Key)) { Model = assigned.GetValueOrDefault(m.Key) ?? dispatched.Model };
        }).ToArray();
        int? round = null;
        if (Field("speakerSelection") != null && agents.Length > 0)
        {
            var selections = (long)db.Scalar("""
                SELECT count(*) FROM events WHERE run_id=$p0 AND type='rolecrew.huddle.speaker_selected'
                """, h.Run)!;
            // QA-13: a turn that only handed tool results back to the same member is not a speaking turn.
            var continued = (long)db.Scalar("""
                SELECT count(*) FROM events WHERE run_id=$p0 AND type='rolecrew.huddle.continued'
                """, h.Run)!;
            // A selected speaker can be awaiting approval, or its turn can fail. Either belongs to its round.
            // Older histories have no speaker selections. Their last failed turn still belongs to its round.
            var positions = selections == 0 ? turns.Count - continued : Math.Max(turns.Count(t => t.Status != "failed") - continued, selections);
            round = checked((int)Math.Max(1, (positions + agents.Length - 1) / agents.Length));
        }
        var steps = db.Query("SELECT section,value FROM ledger WHERE run_id=$p0 AND section IN ('plan','progress') ORDER BY seq",
            r => new LedgerEntry(r.GetString(0),r.GetString(1)), h.Run);
        return new(h.Run, crew, Field("goal")!, h.State, h.LastSeq, Field("crewFile") ?? crew,
            h.CreatedAt, h.UpdatedAt, spend, Field("budgetUsd"), approvals.Length, h.Branch, agents, round, steps, h.EndReason, h.EndDetail, Field("workspace"), Field("crewFile"),
            created.TryGetProperty("maxRounds", out var rounds) && rounds.ValueKind == JsonValueKind.Number ? rounds.GetInt32() : null,
            created.TryGetProperty("maxTokens", out var tokens) && tokens.ValueKind == JsonValueKind.Number ? tokens.GetInt64() : null)
        {
            PlainFolder = Field("plainCopy") != null,
            ReplyIssue = approvals.Select(a => a.Request is { } row && row.TryGetProperty("replyIssue", out var issue)
                ? issue.GetString() : null).FirstOrDefault(issue => issue != null),
            AppliedChanges = h.EndReason == null ? [] : AppliedChanges(db, h.Run)
        };
    }

    public string RunState(string run) => Transaction(false, db => State(db, run));

    public RunSummaryRecord RunSummary(string run) => Transaction(false, db => ReadSummaries(db, run).SingleOrDefault()
        ?? throw new InvalidOperationException("Unknown run."));
    public IReadOnlyList<RunSummaryRecord> RunSummaries() => Transaction(false, db => ReadSummaries(db, null));
}
