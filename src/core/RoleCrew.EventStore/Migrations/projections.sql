CREATE TABLE runs (
    run_id TEXT PRIMARY KEY, state TEXT NOT NULL, last_seq INTEGER NOT NULL
);
CREATE TABLE turns (
    run_id TEXT NOT NULL REFERENCES runs, turn_id TEXT NOT NULL, lease_id TEXT NOT NULL,
    agent TEXT NOT NULL, preview TEXT NOT NULL, expires TEXT NOT NULL,
    may_write INTEGER NOT NULL, status TEXT NOT NULL, PRIMARY KEY(run_id, turn_id)
);
CREATE INDEX turns_expiry ON turns(expires) WHERE status='active';
CREATE TABLE thread (
    run_id TEXT NOT NULL REFERENCES runs, seq INTEGER NOT NULL, message TEXT NOT NULL,
    turn TEXT, actor TEXT, recipients TEXT, text TEXT NOT NULL, complete INTEGER NOT NULL,
    PRIMARY KEY(run_id,message)
);
CREATE TABLE ledger (
    run_id TEXT NOT NULL REFERENCES runs, seq INTEGER NOT NULL, section TEXT NOT NULL,
    value TEXT NOT NULL, PRIMARY KEY(run_id,seq)
);
CREATE TABLE costs (
    run_id TEXT NOT NULL REFERENCES runs, seq INTEGER NOT NULL, turn TEXT NOT NULL, tokens_in INTEGER NOT NULL,
    tokens_out INTEGER NOT NULL, usd TEXT, price_status TEXT NOT NULL, PRIMARY KEY(run_id, seq)
);
CREATE TABLE approvals (
    run_id TEXT NOT NULL REFERENCES runs, seq INTEGER NOT NULL, approval TEXT NOT NULL,
    turn TEXT NOT NULL, kind TEXT NOT NULL, detail TEXT NOT NULL, rule TEXT, status TEXT NOT NULL,
    note TEXT, allow_rule TEXT, PRIMARY KEY(run_id, approval)
);
