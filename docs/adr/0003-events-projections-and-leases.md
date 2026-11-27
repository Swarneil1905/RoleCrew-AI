# ADR-0003 · Persist runs as append-only events

Recorded November 27, 2026 from the approved Windows beta design.

After a crash the owner needs to know what an agent did, which decision authorized it and whether repeating a turn could change a file twice. A mutable “running” or “done” flag cannot answer those questions.

**Decision.** The core is the single writer to the profile's SQLite database in WAL mode. Assign the next contiguous per-run sequence number in the same transaction that appends the event and updates its projections. Publish events to subscribers after commit. Rebuild projections by replaying events in sequence. Keep large artifacts outside SQLite and reference them by hash.

Acquire an attempt lease before dispatch. On recovery, interrupt an incomplete turn whose lease expired. A read-only turn can resume when the owner requests it. Where a write or external call may already have taken effect, enter NeedsReconciliation and show the owner the evidence before retrying. A separate worktree write lease limits file changes to one agent at a time.

**Trade-off.** Replay and migration need deterministic tests. Mutable tables alone lose the decision trail. A hosted workflow service would add an infrastructure dependency to an offline desktop app.

**How to verify.** Rebuild a projection from an empty state and compare it with the live projection. Exercise failure before and after commit, a stale writer, and a crash during a possible write. The last case must reach reconciliation without dispatching the write again. Event storage is #6 and the golden transcript is #10.
