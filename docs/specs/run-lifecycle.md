# Run lifecycle and the local model dispatch path

`runs.start` accepts a one-agent crew ID `ollama:<installed-model-name>`, a nonempty workspace label, and a goal. This initial text-only crew reads no workspace files. The start call persists the owner message and exact dispatch preview, then returns `awaiting_approval`; it performs no HTTP request.

`preview.get` accepts either the run ID or the preview ID. Review its packet, destination, token caps and price before calling `approvals.decide` with `approvalId` equal to the preview ID, `decision: approve`, and `note` equal to the returned `consentScope`. The scope is immutable and single-use. Rejection cancels the awaiting run. Local Ollama inference has a known provider charge of zero; token budgets still apply. Crew limits persist across runs and cannot be raised by an individual run.

The Host composes the existing ModelRuntime through the runtime interface and the Engine creates a fresh session for every authorized dispatch. Streaming message events, the completed message, usage and terminal run state are committed to SQLite and replay through the existing subscription transport. `runs.list` and `runs.get` read persisted state after restart.

All state transitions are validated in the event projection, including recovery events, so raw append callers cannot bypass the state machine. Transition commands compare the expected state inside a write transaction; concurrent contenders commit one transition event. Completed, failed and cancelled runs are terminal. Recovery pauses an orphaned running run even if the previous process stopped before acquiring its attempt lease. Possible external writes continue to require explicit reconciliation.

Run the EventStore and Golden executable suites in Release. Golden includes an injected HTTP handler driving the real Ollama ModelRuntime through Host handlers without contacting a provider. It verifies preview-before-dispatch, exact packet and output cap, persisted chunks, and query results. EventStore checks every state pair, competing transitions, replay and crash recovery. Existing CI executes both suites.
