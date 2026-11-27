# ADR-0004 · Use one runtime contract and supervise CLI processes

Recorded November 27, 2026 from the approved Windows beta design.

An HTTP model, a coding CLI and a scripted test runtime can each take a turn. The engine needs consistent streaming, cancellation and approval behavior across all three.

**Decision.** The engine depends on IAgentRuntime. The host wires in concrete adapters. An HTTP adapter runs inside the .NET core and calls its configured endpoint, including an independently running Ollama server. Each CLI agent session uses a supervised child process and a structured protocol, Codex app-server or ACP. A CLI permission request enters the engine's policy and approval path. FakeRuntime supplies deterministic turns for tests. The shipped app shows real activity.

**Trade-off.** Issue #3 uses the phrase “one process per runtime”. The approved system design scopes process supervision to CLI agent sessions. Putting each HTTP adapter in a child would add process and credential-transfer boundaries without isolating the model server itself. Scraping terminal text would also lose typed tool and approval events.

**How to verify.** Run the same runtime contract checks against scripted adapters. Cancel an HTTP turn and verify request cancellation. Stop a CLI turn and verify that its process exits within the supervision deadline and its partial output remains visible. After a crash, start a fresh CLI session with reconstructed context. Runtime contracts and adapters are tracked in #27 through #29.
