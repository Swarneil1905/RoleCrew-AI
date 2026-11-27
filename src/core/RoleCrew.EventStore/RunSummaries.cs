using System.Text.Json;

namespace RoleCrew.EventStore;

public sealed record RunSummaryRecord(string RunId, string CrewId, string Goal, string State, long LastSeq);

public sealed partial class SqliteEventStore
{
    private const string SummarySql = """
        SELECT r.run_id,r.state,r.last_seq,e.payload
        FROM runs r JOIN events e ON e.run_id=r.run_id AND e.seq=1
        """;

    private static RunSummaryRecord DecodeSummary(Microsoft.Data.Sqlite.SqliteDataReader row)
    {
        using var payload = JsonDocument.Parse(row.GetString(3));
        return new(row.GetString(0), payload.RootElement.GetProperty("crewId").GetString()!,
            payload.RootElement.GetProperty("goal").GetString()!, row.GetString(1), row.GetInt64(2));
    }

    public RunSummaryRecord RunSummary(string run) => Transaction(false, db =>
        db.Query(SummarySql + " WHERE r.run_id=$p0", DecodeSummary, run).SingleOrDefault()
            ?? throw new InvalidOperationException("Unknown run."));

    public IReadOnlyList<RunSummaryRecord> RunSummaries() => Transaction(false, db =>
        db.Query(SummarySql + " ORDER BY r.rowid DESC", DecodeSummary));
}
