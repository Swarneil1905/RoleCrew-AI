# Codex app-server contract evidence

`dotnet run --project tests/RoleCrew.Tests.Codex` launches this test executable as a
separate JSON-lines peer through the public `CodexRuntime` entry point. The peer
is hand-authored from the installed CLI's generated v2 schema and the official
[app-server documentation](https://developers.openai.com/codex/app-server).
Its turn/tool/approval messages are synthetic protocol examples, **not a recording
of a model executing tools**. Tests check both command and file approvals,
single-use response IDs, denial, cancellation, sequential turns, malformed JSON,
unexpected requests, provider failure, and child exit. All resulting turn streams
run the shared `TurnContract` invariants.

`fixtures/initialize.ndjson` is an actual initialize request/response and initialized
notification captured on Windows on 2026-11-27 from `codex-cli
0.171.0-alpha.13.2`. Only `result.codexHome` is redacted. The subprocess peer replays
that server response; probe checks its version. Regenerate with
`./tests/RoleCrew.Tests.Codex/capture-initialize.ps1 -CodexExecutable <absolute-exe>`.
The script sends no model prompt or approval. The CLI's own generated types were
inspected using `codex app-server generate-ts --out artifacts/codex-schema` (the
generated scratch directory is not committed).

The normal adapter also passed a real `initialize`, `initialized`, and
`thread/start` exchange against that installed CLI on 2026-11-27:
`dotnet run --project tests/RoleCrew.Tests.Codex -- --live <absolute-codex-exe>`.
This optional smoke test creates an ephemeral, read-only thread and disposes it;
it does not start a paid/model turn. CI uses the deterministic subprocess peer,
so live model streaming and real approval execution remain unverified here.

Production configuration requires an executable and explicit workspace directory.
The default arguments are `app-server --listen stdio://`; `ArgumentPrefix` permits
an executable launcher (also used for the test peer). Never accept either value
from an untrusted prompt. Threads use `read-only`, `untrusted`, and reviewer `user`.
Only individual `accept`/`decline` replies are supported: no session-wide grants,
policy amendments, automatic approval, shell invocation, or permission bypass.
Unknown server requests receive a JSON-RPC error and fail the turn closed.

Request/reply operations time out after 30 seconds (configurable). Active streams
and human approvals wait until completion, cancellation, or disposal. Cancel
attempts `turn/interrupt` for at most two seconds, then tears down the child tree;
cancelled/failed sessions cannot be reused. Completed sessions support another
turn. Stderr is drained without retaining logs or secrets. Missing token/model/cost
information remains null. Codex's pending `item/started` precedes its approval
request; it describes proposed work, not permission to execute it.

Token receipts subtract the prior turn's cumulative `tokenUsage.total` baseline
from the latest total, so multiple model calls in a tool loop are included.
Missing counts invalidate that counter's baseline until a later total restores
it; receipts remain null when a turn cannot be isolated honestly. Tests include
multiple updates, subsequent turns, a missing receipt, and partial token counts.
