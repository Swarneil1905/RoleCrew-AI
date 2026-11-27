CREATE TABLE events (
    run_id TEXT NOT NULL,
    seq INTEGER NOT NULL CHECK(seq > 0),
    event_id TEXT NOT NULL UNIQUE,
    type TEXT NOT NULL,
    version INTEGER NOT NULL,
    actor_kind TEXT NOT NULL,
    actor_id TEXT,
    payload TEXT NOT NULL CHECK(json_valid(payload)),
    causation_id TEXT,
    correlation_id TEXT,
    ts TEXT NOT NULL,
    PRIMARY KEY(run_id, seq)
) WITHOUT ROWID;

CREATE TRIGGER events_no_update BEFORE UPDATE ON events BEGIN SELECT RAISE(ABORT, 'Immutable event'); END;
CREATE TRIGGER events_no_delete BEFORE DELETE ON events BEGIN SELECT RAISE(ABORT, 'Immutable event'); END;
CREATE TRIGGER events_no_replace BEFORE INSERT ON events
WHEN EXISTS (SELECT 1 FROM events WHERE event_id=NEW.event_id OR (run_id=NEW.run_id AND seq=NEW.seq))
BEGIN SELECT RAISE(ABORT, 'Duplicate event'); END;
