using System.Globalization;
using static RoleCrew.EventStore.DbSession;

namespace RoleCrew.EventStore;

public sealed partial class SqliteEventStore
{
    private static void Changed(int count)
    {
        if (count != 1) throw new InvalidOperationException("Event does not match the current run or turn.");
    }

    private static void Project(DbSession db, StoredEvent item)
    {
        var (run, seq, e) = item;
        var p = e.Payload;
        string? Field(string key) => p.TryGetProperty(key, out var field) ? field.GetString() : null;
        var turn = Field("turnId");
        var message = Field("messageId");
        if (e.Version != 1) throw new InvalidOperationException("Unsupported stored event version.");
        if (e.Type == "run.created" || (run == ProfileStream && seq == 1))
            db.Execute("INSERT INTO runs VALUES($p0,'planned',0)", run);
        Changed(db.Execute("UPDATE runs SET last_seq=$p1 WHERE run_id=$p0 AND last_seq=$p2", run, seq, seq - 1));
        switch (e.Type)
        {
            case "connection.added":
                db.Execute("INSERT INTO connections(connection_id,provider,endpoint,label) VALUES($p0,$p1,$p2,$p3)",
                    Field("connectionId"), Field("provider"), Field("endpoint"), Field("label"));
                break;
            case "connection.removed":
                Changed(db.Execute("DELETE FROM connections WHERE connection_id=$p0", Field("connectionId")));
                db.Execute("DELETE FROM model_prefs WHERE connection_id=$p0", Field("connectionId"));
                db.Execute("DELETE FROM model_prices WHERE connection_id=$p0", Field("connectionId"));
                break;
            case "model.enabled_changed":
                db.Execute("INSERT INTO model_prefs VALUES($p0,$p1,$p2) ON CONFLICT(connection_id,model_id) DO UPDATE SET enabled=excluded.enabled",
                    Field("connectionId"), Field("modelId"), p.GetProperty("enabled").GetBoolean() ? 1 : 0);
                break;
            case "price.set":
                db.Execute("INSERT INTO model_prices VALUES($p0,$p1,$p2,$p3) ON CONFLICT(connection_id,model_id) DO UPDATE SET input_per_million=excluded.input_per_million, output_per_million=excluded.output_per_million",
                    Field("connectionId"), Field("modelId"), Field("inputPerMillion"), Field("outputPerMillion"));
                break;
            case "connection.tested":
                Changed(db.Execute("UPDATE connections SET reachable=$p1,model_count=$p2,message=$p3 WHERE connection_id=$p0",
                    Field("connectionId"), p.GetProperty("reachable").GetBoolean() ? 1 : 0, p.GetProperty("modelCount").GetInt64(), Field("message")));
                break;
            case "run.state_changed":
                RunStateMachine.Require(Field("from")!, Field("to")!);
                Changed(db.Execute("UPDATE runs SET state=$p1 WHERE run_id=$p0 AND state=$p2", run, Field("to"), Field("from")));
                if (Field("to") is "paused" or "cancelled" or "failed" or "needs_reconciliation")
                    db.Execute("""
                        UPDATE approvals SET status='expired' WHERE run_id=$p0 AND status='pending'
                        AND NOT ($p1='needs_reconciliation' AND kind='ask_human' AND turn='')
                        """, run, Field("to"));
                break;
            case "turn.started":
                Changed(db.Execute("""
                    INSERT INTO turns VALUES($p0,$p1,$p2,$p3,$p4,$p5,0,'active')
                    ON CONFLICT(run_id,turn_id) DO UPDATE SET lease_id=excluded.lease_id,agent=excluded.agent,
                    preview=excluded.preview,expires=excluded.expires,may_write=0,status='active' WHERE turns.status='retryable'
                    """, run, turn, e.EventId, Field("agentId"), Field("previewId"), Field("leaseExpiresAt")));
                break;
            case "rolecrew.turn.write_intent":
                Changed(db.Execute("UPDATE turns SET may_write=1 WHERE run_id=$p0 AND turn_id=$p1 AND lease_id=$p2 AND status='active'",
                    run, turn, Field("leaseId")));
                break;
            case "turn.completed":
                var outcome = Field("stopReason") switch { "failed" => "failed", "cancelled" => "cancelled", _ => "completed" };
                Changed(db.Execute("UPDATE turns SET status=$p2 WHERE run_id=$p0 AND turn_id=$p1 AND status='active'",run,turn,outcome));
                break;
            case "turn.interrupted":
                var risk = p.GetProperty("mayHaveWritten").GetBoolean();
                Changed(db.Execute("""
                    UPDATE turns SET status=$p2 WHERE run_id=$p0 AND turn_id=$p1 AND status='active' AND may_write=$p3
                    """, run, turn, risk ? "uncertain" : "retryable", risk));
                break;
            case "rolecrew.turn.reconciled":
                var status = Field("decision") switch { "already_applied" => "completed", "retry" => "retryable",
                    "stop" => "stopped", _ => throw new InvalidOperationException("Unknown reconciliation.") };
                Changed(db.Execute("""
                    UPDATE turns SET status=$p3 WHERE run_id=$p0 AND turn_id=$p1 AND lease_id=$p2 AND status='uncertain'
                    """, run, turn, Field("leaseId"), status));
                break;
            case "message.user_posted":
                db.Execute("INSERT INTO thread VALUES($p0,$p1,$p2,NULL,$p3,$p4,$p5,1)",
                    run, seq, e.EventId, e.Actor.Id, p.GetProperty("to").GetRawText(), Field("text"));
                break;
            case "message.started":
                db.Execute("INSERT INTO thread VALUES($p0,$p1,$p2,$p3,$p4,NULL,'',0)",run,seq,message,turn,e.Actor.Id);
                break;
            case "message.delta":
                Changed(db.Execute("UPDATE thread SET text=text||$p3 WHERE run_id=$p0 AND message=$p1 AND turn=$p2 AND complete=0",
                    run,message,turn,Field("text")));
                break;
            case "message.completed":
                Changed(db.Execute("UPDATE thread SET complete=1 WHERE run_id=$p0 AND message=$p1 AND turn=$p2 AND complete=0",run,message,turn));
                break;
            case "rolecrew.ledger.updated":
                var section = Field("section");
                var value = Field("value");
                switch (Field("op"))
                {
                    case "remove":
                        db.Execute("DELETE FROM ledger WHERE run_id=$p0 AND section=$p1 AND value=$p2",run,section,value);
                        break;
                    case "set":
                        db.Execute("DELETE FROM ledger WHERE run_id=$p0 AND section=$p1",run,section);
                        goto case "append";
                    case "append":
                        db.Execute("INSERT INTO ledger VALUES($p0,$p1,$p2,$p3)",run,seq,section,value);
                        break;
                }
                break;
            case "rolecrew.usage.recorded":
                db.Execute("INSERT INTO costs VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6)",run,seq,turn,
                    p.GetProperty("tokensIn").GetInt64(),p.GetProperty("tokensOut").GetInt64(),Field("usd"),Field("priceStatus"));
                break;
            case "rolecrew.approval.requested":
                db.Execute("INSERT INTO approvals VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,'pending',NULL,NULL)",
                    run,seq,Field("approvalId"),turn ?? "",Field("kind"),Field("detail"),Field("rule"));
                break;
            case "rolecrew.approval.decided":
                Changed(db.Execute("""
                    UPDATE approvals SET status=$p2,note=$p3,allow_rule=$p4 WHERE run_id=$p0 AND approval=$p1 AND status='pending'
                    """,run,Field("approvalId"),Field("decision"),Field("note"),Field("alwaysAllowRuleId")));
                break;
        }
    }

    public RunSnapshot Snapshot(string run) => Transaction(false, db => new RunSnapshot(State(db,run), Head(db,run),
        db.Query("SELECT turn_id,lease_id,agent,preview,expires,may_write,status FROM turns WHERE run_id=$p0 ORDER BY turn_id",
            r => new Turn(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),
                DateTimeOffset.Parse(r.GetString(4), CultureInfo.InvariantCulture),r.GetBoolean(5),r.GetString(6)), run),
        db.Query("SELECT message,turn,actor,recipients,text,complete FROM thread WHERE run_id=$p0 ORDER BY seq",
            r => new ThreadMessage(r.GetString(0),Optional(r,1),Optional(r,2),Optional(r,3),r.GetString(4),r.GetBoolean(5)), run),
        db.Query("SELECT section,value FROM ledger WHERE run_id=$p0 ORDER BY seq",r => new LedgerEntry(r.GetString(0),r.GetString(1)), run),
        db.Query("SELECT turn,tokens_in,tokens_out,usd,price_status FROM costs WHERE run_id=$p0 ORDER BY seq",
            r => new Usage(r.GetString(0),r.GetInt64(1),r.GetInt64(2),Optional(r,3),r.GetString(4)), run),
        db.Query("SELECT approval,turn,kind,detail,rule,status,note,allow_rule FROM approvals WHERE run_id=$p0 ORDER BY seq",
            r => new Approval(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),Optional(r,4),r.GetString(5),
                Optional(r,6),Optional(r,7)), run)));

    public ModelPreferences Preferences() => Transaction(false, db => new ModelPreferences(
        db.Query("SELECT connection_id,model_id,enabled FROM model_prefs", r => (r.GetString(0), r.GetString(1), r.GetBoolean(2)))
            .ToDictionary(x => (x.Item1, x.Item2), x => x.Item3),
        db.Query("SELECT connection_id,model_id,input_per_million,output_per_million FROM model_prices",
            r => (r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)))
            .ToDictionary(x => (x.Item1, x.Item2), x => (x.Item3, x.Item4))));

    public IReadOnlyList<ConnectionRecord> Connections() => Transaction(false, db =>
        db.Query("SELECT connection_id,provider,endpoint,label,reachable,model_count,message FROM connections ORDER BY rowid",
            r => new ConnectionRecord(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.IsDBNull(4) ? null : r.GetBoolean(4), r.IsDBNull(5) ? null : r.GetInt64(5), Optional(r, 6))));
}

public sealed record ModelPreferences(IReadOnlyDictionary<(string Connection, string Model), bool> Enabled,
    IReadOnlyDictionary<(string Connection, string Model), (string Input, string Output)> Prices);

public sealed record ConnectionRecord(string ConnectionId, string Provider, string Endpoint, string Label,
    bool? Reachable, long? ModelCount, string? Message);
