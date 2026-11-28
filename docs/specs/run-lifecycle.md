# Run lifecycle and the local model dispatch path

`runs.start` accepts a one-agent crew ID `ollama:<installed-model-name>`, a nonempty workspace label, and a goal. This initial text-only crew reads no workspace files. The start call persists the owner message and exact dispatch preview, then returns `awaiting_approval`; it performs no HTTP request.

`preview.get` accepts either the run ID or the preview ID. Review its packet, destination, token caps and price before calling `approvals.decide` with the preview ID, `decision: approve`, and the returned `consentScope`. Older clients can still send the scope in `note`. The scope is immutable and single-use. Local Ollama inference has a known provider charge of zero. Token budgets apply even when a saved rule authorizes a dispatch.

Both dispatches and runtime permission requests appear in `approvals.list` and the run journal. Each request identifies the agent, affected files, triggering rule, and estimated cost when known. Runtime requests point to the preview that started the turn. A dispatch has no turn ID and an empty file list in the current text-only crew. The generated approval ID identifies a single owner decision across runtime sessions.

Rejecting a dispatch cancels the run and records the supplied note. Editing an instruction replaces the pending packet and requires review of its new preview. Editing an active runtime request fences the current attempt before publishing the replacement. An attempt with prior write permission requires inspection and reconciliation first. Approval of a runtime operation records possible side effects before notifying the adapter. Pausing, stopping or restarting the core fences stale runtime replies.

To save a crew rule, send `approve` with the request’s `savableRuleId` in `alwaysAllowRuleId` and the current consent scope. Future matching dispatches record an automatic decision and reserve budget atomically. The match includes the crew, workspace, agent, destination, packet hash, output cap, rates and budgets. Runtime operations have one-time decisions. Startup and replay never restart a pending operation automatically.

The Host composes the existing ModelRuntime through the runtime interface and the Engine creates a fresh session for every authorized dispatch. Streaming message events, the completed message, usage and terminal run state are committed to SQLite and replay through the existing subscription transport. `runs.list` and `runs.get` read persisted state after restart.

All state transitions are validated in the event projection, including recovery events, so raw append callers cannot bypass the state machine. Transition commands compare the expected state inside a write transaction; concurrent contenders commit one transition event. Completed, failed and cancelled runs are terminal. Recovery pauses an orphaned running run even if the previous process stopped before acquiring its attempt lease. Possible external writes continue to require explicit reconciliation.

Run the EventStore and Golden executable suites in Release. Golden includes an injected HTTP handler driving the real Ollama ModelRuntime through Host handlers without contacting a provider. It verifies preview-before-dispatch, exact packet and output cap, persisted chunks, and query results. EventStore checks every state pair, competing transitions, replay and crash recovery. Existing CI executes both suites.

## Ledger rounds and stalls

A run whose ledger has a plan runs the lead one turn per round until every plan item has a `done` step. A run without a plan is one turn, as before.

- A round has advanced when, since that turn began, a plan item or step status changed, a handoff completed (`rolecrew.handoff.completed`), or an artifact was recorded (`rolecrew.artifact.recorded`). The ledger stores the fingerprint of these in the progress record's `mark`.
- A round that did not advance adds one stall. Advancing resets the count to 0.
- Every third stall alternates. The first re-plans: the ledger records a decision and the next turn's input asks the lead to revise the plan. The next one asks the owner: the run moves to `awaiting_approval` with an approval of kind `ask_human` and stops between turns. The cycle then starts over.
- Each follow-up round presents the updated goal, plan, facts and decisions in a fresh dispatch preview. The owner approves that packet before it reaches the lead.
- Stall escalation records the updated ledger and the pending question atomically. After restart, `approvals.list` still shows the question. An owner answer publishes the new dispatch preview in the same transaction. Rejecting the question cancels the run.
- The progress section is one typed record (steps with a status of pending, working, done or blocked, stall count, replans, next speaker, mark). Writers go through `LedgerService.ApplyUpdate`; plain text is rejected and a stored plain-text row is ignored on read.
