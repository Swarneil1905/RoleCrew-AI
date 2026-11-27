# ACP runtime compatibility and evidence

Verified 2026-11-27 against published official npm packages. Source licenses are Apache-2.0 for both agents; the ACP TypeScript SDK is Apache-2.0. Our runtime implements ACP v1 JSON-RPC over newline-delimited UTF-8 stdio. It does not import upstream implementation code.

| Package | Exact version | Evidence |
| --- | --- | --- |
| `@google/gemini-cli` | `0.71.1` | Published `bundle/gemini.js`; native `--acp --approval-mode default`; real initialize capture |
| `@agentclientprotocol/claude-agent-acp` | `0.93.0` | Published `dist/index.js` / `dist/acp-agent.js`; SDK `1.9.0`, Claude Agent SDK `0.3.300`; real initialize capture |

Claude `0.93.0` is the last stable v1 release checked under the current package name: `0.94.0` changes its ACP SDK dependency to `2.0.0`. The latest queried release, `0.113.0`, uses SDK `2.12.0` and is **not supported by this adapter**. The deprecated `@zed-industries/claude-agent-acp` package is not used. Protocol v2 requires a separate migration and new contracts.

Install the supported agents explicitly using `npm ci --prefix tools/acp --ignore-scripts --no-audit --no-fund`. The lockfile pins transitive packages and npm integrity checks. Configure `AcpLaunch.FromPackage(nodeExecutable, absolutePackageDirectory, absoluteWorkspaceDirectory, gemini)` and supply it to `AcpRuntime`. The helper checks package name and exact version before selecting its direct Node entry point, so Windows does not need a `.cmd` shell shim. The CLI's normal configured authentication must already work. No authentication flows, trust changes, permission bypass flags, MCP servers, or client filesystem/terminal capabilities are supplied automatically. `ProbeAsync` verifies initialization, not account readiness; session startup can still fail when authentication is missing.

## Captured versus constructed evidence

`tests/RoleCrew.Tests.Contract/fixtures/acp-{gemini,claude}-initialize.json` are actual stdout responses, captured on Windows from the exact packages above. Each process ran with an empty isolated home, without API credentials. The only request sent was:

```json
{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":1,"clientCapabilities":{},"clientInfo":{"name":"RoleCrew","version":"1"}}}
```

No session/prompt requests or paid model calls were made. Gemini additionally wrote an untrusted-project-hooks notice to stderr; this is not part of the protocol fixture. The offline Node peer replays each captured initialize response. Its session, tool, permission, error, and cancellation cases are **constructed protocol conformance cases**, not captured model turns. They verify request shapes, cwd, per-turn correlation, two turns on a session, one-time-only permissions, duplicate/stale decisions, partial-output crash, malformed/foreign-session data, overlap rejection, and caller cancellation using the shared `TurnContract` invariants.

Permission decisions select only the supplied `allow_once` option after explicit approval. Reject, missing one-time options, or cancellation never selects persistent permission. Existing CLI policies still govern which operations ask permission; this adapter is not an OS sandbox. Permissions concern the emitted request; the runtime does not claim to intercept every native tool. Tool calls are correlated by ID, and every stream ends with unknown usage (ACP v1 does not reliably supply token/cost receipts here) followed by exactly one terminal event. Provider diagnostics and stderr are not exposed in normalized error text.

Partial tool updates accumulate title, kind, status, locations, input and output by tool-call ID. ACP v1 omitted/null fields preserve earlier values; concrete arrays replace collections. Permission requests use that same accumulated state and fall back to “Agent operation” with unknown scope when metadata is unavailable. Regression cases cover ID-only permissions with null locations and metadata/input/output delivered separately from execution status. See the [v1 tool-call rules](https://github.com/agentclientprotocol/agent-client-protocol/blob/main/docs/protocol/v1/tool-calls.mdx), including the distinction between omitted/null raw values and concrete replacements.

The core supervises the process, limits each protocol line to 1 MiB, bounds queued events, serializes stdin writes, and uses a 15-second initialization deadline. Cancellation sends `session/cancel`, then terminates the process; a cancelled session must be recreated. Disposal kills the process tree; Windows also uses a kill-on-close job object to contain descendants after their parent exits. Assignment follows process start, so the job is lifecycle containment for trusted pinned CLI binaries, not a hostile-executable security boundary. Normal completed turns retain the session for the next prompt. Unknown client requests receive method-not-found and never perform IO.

Sources: [Gemini CLI source](https://github.com/google-gemini/gemini-cli), [Claude ACP source](https://github.com/agentclientprotocol/claude-agent-acp), [ACP v1 schema](https://github.com/agentclientprotocol/agent-client-protocol/tree/main/schema/v1), [TypeScript SDK](https://github.com/agentclientprotocol/typescript-sdk). Exact package source and integrity are available through the committed npm lockfile.

Limitations: live authenticated model turns were not exercised; no claim is made about newer agent versions, ACP v2, attachment prompts, subagent sessions, or interactive questions beyond ACP permission requests. Unexpected cross-session updates fail closed. Client-side filesystem and terminal methods remain unsupported. The adapter is available to core composition; UI/runtime registry wiring is outside issue #29.
