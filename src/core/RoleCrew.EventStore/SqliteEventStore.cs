using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace RoleCrew.EventStore;

public sealed partial class SqliteEventStore
{
    /// <summary>Reserved stream for profile-level events (provider connections); never a run.</summary>
    public const string ProfileStream = "profile";
    private const string ConnectionsTable = """
        CREATE TABLE IF NOT EXISTS connections (
            connection_id TEXT PRIMARY KEY, provider TEXT NOT NULL, endpoint TEXT NOT NULL, label TEXT NOT NULL,
            reachable INTEGER, model_count INTEGER, message TEXT
        )
        """;
    private const string ModelTables = """
        CREATE TABLE IF NOT EXISTS model_prefs (
            connection_id TEXT NOT NULL, model_id TEXT NOT NULL, enabled INTEGER NOT NULL, PRIMARY KEY(connection_id, model_id)
        );
        CREATE TABLE IF NOT EXISTS model_prices (
            connection_id TEXT NOT NULL, model_id TEXT NOT NULL, input_per_million TEXT NOT NULL, output_per_million TEXT NOT NULL,
            PRIMARY KEY(connection_id, model_id)
        )
        """;
    private readonly string connectionString;
    private readonly TimeProvider clock;
    private readonly EventContract contract;
    private readonly Func<string> nextEventId;

    public SqliteEventStore(string databasePath, TimeProvider? clock = null, IEnumerable<string>? knownSecrets = null,
        Func<string>? nextEventId = null, Func<string, string>? redact = null)
    {
        this.clock = clock ?? TimeProvider.System;
        this.nextEventId = nextEventId ?? (() => Guid.NewGuid().ToString("N"));
        contract = new EventContract(knownSecrets, redact);
        connectionString = new SqliteConnectionStringBuilder {
            DataSource = Path.GetFullPath(databasePath), ForeignKeys = true, Pooling = false
        }.ToString();
        using var connection = Connect();
        using var journal = connection.CreateCommand();
        journal.CommandText = "PRAGMA journal_mode=WAL";
        if (!Equals(journal.ExecuteScalar(), "wal")) throw new InvalidOperationException("WAL mode is required.");
        using (var tx = connection.BeginTransaction(deferred: false))
        {
            var db = new DbSession(connection, tx);
            switch ((long)db.Scalar("PRAGMA user_version")!)
            {
                case 0:
                    db.Execute(EventContract.Resource("001.sql"));
                    db.Execute(EventContract.Resource("projections.sql"));
                    db.Execute(ConnectionsTable);
                    db.Execute(ModelTables);
                    db.Execute("PRAGMA user_version=3");
                    break;
                case 1:
                    db.Execute(ConnectionsTable);
                    db.Execute(ModelTables);
                    db.Execute("PRAGMA user_version=3");
                    break;
                case 2:
                    db.Execute(ModelTables);
                    db.Execute("PRAGMA user_version=3");
                    break;
                case 3: break;
                default: throw new InvalidOperationException("Unsupported event store version.");
            }
            db.Execute("CREATE INDEX IF NOT EXISTS events_run_type_seq ON events(run_id,type,seq)");
            tx.Commit();
        }
        RecoverExpired();
    }

    private SqliteConnection Connect()
    {
        var connection = new SqliteConnection(connectionString);
        try
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA synchronous=NORMAL";
            command.ExecuteNonQuery();
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    private T Transaction<T>(bool write, Func<DbSession, T> operation)
    {
        using var connection = Connect();
        using var tx = connection.BeginTransaction(deferred: !write);
        try
        {
            var result = operation(new DbSession(connection, tx));
            tx.Commit();
            return result;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            throw new InvalidOperationException("The operation conflicts with existing run history.", ex);
        }
    }

    private static long Head(DbSession db, string run) =>
        (long?)db.Scalar("SELECT last_seq FROM runs WHERE run_id=$p0", run) ?? 0;
    private static string State(DbSession db, string run) =>
        (string?)db.Scalar("SELECT state FROM runs WHERE run_id=$p0", run)
        ?? throw new InvalidOperationException("Unknown run.");
    private static string Stamp(DateTimeOffset value) => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
    private static StoredEvent Decode(SqliteDataReader r) => new(r.GetString(0), r.GetInt64(1),
        new EventData(r.GetString(2), r.GetString(3), new(r.GetString(4), DbSession.Optional(r, 5)),
            DateTimeOffset.Parse(r.GetString(6), CultureInfo.InvariantCulture), JsonSerializer.Deserialize<JsonElement>(r.GetString(7)),
            r.GetInt32(8), DbSession.Optional(r, 9), DbSession.Optional(r, 10)));

    private const string SelectEvents = """
        SELECT run_id,seq,event_id,type,actor_kind,actor_id,ts,payload,version,causation_id,correlation_id FROM events
        """;

    public IReadOnlyList<StoredEvent> Read(string run, long afterSeq = 0) =>
        Transaction(false, db => db.Query(SelectEvents + " WHERE run_id=$p0 AND seq>$p1 ORDER BY seq", Decode, run, afterSeq));

    public string Redact(string text) => contract.Scrub(text);
    public long LastSequence(string run) => Transaction(false, db => Head(db, run));

    public void Append(string run, long expectedLastSeq, params EventData[] events) =>
        Transaction(true, db => AppendBatch(db, run, expectedLastSeq, events, null));

    public void AppendTurn(AttemptLease lease, long expectedLastSeq, params EventData[] events) =>
        Transaction(true, db => AppendBatch(db, lease.RunId, expectedLastSeq, events, lease));

    private long AppendBatch(DbSession db, string run, long expected, EventData[] events, AttemptLease? lease)
    {
        if (expected < 0 || events.Length == 0) throw new ArgumentException("Supply a position and at least one event.");
        var batch = events.Select((e,i) => contract.Prepare(run, checked(expected + i + 1), e)).ToArray();
        var head = Head(db, run);
        var leaseAgent = lease == null ? null : RequireActive(db, lease);
        if (expected != head)
        {
            var accepted = db.Query(SelectEvents + " WHERE run_id=$p0 AND seq>$p1 ORDER BY seq LIMIT $p2",
                Decode, run, expected, batch.Length);
            if (accepted.Count == batch.Length && accepted.Select(e => e.Data).Zip(batch).All(pair =>
                (pair.First with { Payload = pair.Second.Payload }) == pair.Second &&
                JsonElement.DeepEquals(pair.First.Payload, pair.Second.Payload))) return head;
            throw new InvalidOperationException("Stale run position.");
        }
        foreach (var item in batch)
        {
            if ((run == ProfileStream) != (item.Type.StartsWith("connection.", StringComparison.Ordinal) ||
                    item.Type.StartsWith("model.", StringComparison.Ordinal) || item.Type == "price.set"))
                throw new InvalidOperationException("Connection and model-preference events belong to the profile stream only.");
            if ((item.Actor.Kind == "agent" && (lease == null || item.Actor.Id != leaseAgent))
                || (lease != null && item.Actor.Kind == "user"))
                throw new InvalidOperationException("Actor does not match the attempt lease.");
            if (item.Type is "turn.started" or "turn.interrupted" or "turn.completed"
                or "rolecrew.turn.write_intent" or "rolecrew.turn.reconciled")
                throw new InvalidOperationException("Use the attempt API to change a turn.");
            if (item.Type == "run.state_changed")
            {
                var from = item.Payload.GetProperty("from").GetString();
                var to = item.Payload.GetProperty("to").GetString();
                if (lease != null || from is "paused" or "needs_reconciliation" or "completed" or "failed" or "cancelled"
                    || to == "needs_reconciliation" || (to is "completed" or "failed" or "cancelled" &&
                    (long)db.Scalar("SELECT count(*) FROM turns WHERE run_id=$p0 AND status IN ('active','uncertain')",run)! != 0))
                    throw new InvalidOperationException("Run transition conflicts with attempt recovery.");
            }
            if (item.Payload.TryGetProperty("turnId", out var turn) && turn.ValueKind != JsonValueKind.Null
                && (lease == null || lease.TurnId != turn.GetString()))
                throw new InvalidOperationException("The event requires its turn's live lease.");
            if (item.Type == "rolecrew.approval.decided" && (lease != null || item.Actor.Kind != "user"))
                throw new InvalidOperationException("An approval needs an owner decision.");
            if (item.Type == "message.delta")
            {
                var previous = (string?)db.Scalar("SELECT text FROM thread WHERE run_id=$p0 AND message=$p1",
                    run, item.Payload.GetProperty("messageId").GetString());
                if (previous != null) contract.CheckStreamBoundary(previous, item.Payload.GetProperty("text").GetString()!);
            }
            Insert(db, run, ++head, item);
        }
        return head;
    }

    private static void Insert(DbSession db, string run, long seq, EventData e)
    {
        db.Execute("""
            INSERT INTO events(run_id,seq,event_id,type,version,actor_kind,actor_id,payload,causation_id,correlation_id,ts)
            VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9,$p10)
            """, run, seq, e.EventId, e.Type, e.Version, e.Actor.Kind, e.Actor.Id, e.Payload.GetRawText(),
            e.CausationId, e.CorrelationId, Stamp(e.At));
        Project(db, new(run, seq, e));
    }

    public void Rebuild() => Transaction(true, db =>
    {
        db.Execute("""
            DROP TABLE IF EXISTS approvals; DROP TABLE IF EXISTS costs; DROP TABLE IF EXISTS ledger;
            DROP TABLE IF EXISTS thread; DROP TABLE IF EXISTS turns; DROP TABLE IF EXISTS runs;
            DROP TABLE IF EXISTS connections; DROP TABLE IF EXISTS model_prefs; DROP TABLE IF EXISTS model_prices;
            """);
        db.Execute(EventContract.Resource("projections.sql"));
        db.Execute(ConnectionsTable);
        db.Execute(ModelTables);
        var runs = db.Query("SELECT DISTINCT run_id FROM events ORDER BY run_id", r => r.GetString(0));
        foreach (var run in runs)
        {
            long last = 0;
            while (true)
            {
                var page = db.Query(SelectEvents + " WHERE run_id=$p0 AND seq>$p1 ORDER BY seq LIMIT 256", Decode, run, last);
                foreach (var item in page) { Project(db, item); last = item.Seq; }
                if (page.Count < 256) break;
            }
        }
        return 0;
    });
}
