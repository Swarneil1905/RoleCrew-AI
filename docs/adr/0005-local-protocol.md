# ADR-0005 · Carry schema-generated JSON-RPC over a Windows named pipe

Recorded November 27, 2026 from the approved Windows beta design.

The desktop and core can be rebuilt independently. A renderer that reconnects mid-run must recover committed updates in order and detect an incompatible core before sending a command.

**Decision.** Define versioned request, result and event shapes in JSON Schema under schema/. Generate both C# and TypeScript types. Electron main and the core exchange JSON-RPC 2.0 frames using Content-Length over a current-user-only Windows named pipe. Authenticate the desktop connection with the launch token in system.hello, compare it in constant time and reject a major protocol version mismatch. Main enforces the generated method allowlist.

Expose AG-UI-shaped run, message and tool events and namespace RoleCrew-specific events under rolecrew.*. A subscriber resumes using events.subscribe with its last applied sequence. The core delivers contiguous events.batch notifications from the committed record. A live stream and a replay must produce the same view.

**Trade-off.** Named pipes require platform-specific transport code. A localhost HTTP listener would introduce a TCP endpoint. gRPC would add another toolchain and heavier Electron integration.

**How to verify.** Round-trip a generated type between C# and TypeScript. Reject an invalid launch token, an incompatible major version and an unlisted method. Disconnect between batches and confirm the same final projection after reconnecting. Schema and transport land in #4 and #18.
