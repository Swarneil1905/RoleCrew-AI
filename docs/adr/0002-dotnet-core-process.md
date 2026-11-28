# ADR-0002 · Run the .NET 10 core as a Windows sidecar

Recorded November 27, 2026 from the approved Windows beta design.

A user can reload a view while a CLI agent is working. Run ownership, credentials and recovery need a lifetime independent of that view.

**Decision.** Electron main launches a separate RoleCrew.Core.exe and passes the pipe name, fresh launch token and profile path over stdin. The core owns the database, provider calls, credential access and agent processes. Main places the core and its descendants in a kill-on-close Windows Job Object. A ready handshake precedes the first protocol call. A planned shutdown pauses runs, flushes state and closes children. After an unexpected exit, the replacement core recovers from committed events and leases.

**Trade-off.** Packaging carries a Windows x64 .NET runtime. The beta uses a self-contained core with partial framework trimming and retains reflection serialization for protocol and provider DTOs. An in-process core would couple failures to the UI. Moving the core to TypeScript would require rewriting the provider, vault and recovery behavior that already has .NET coverage.

**How to verify.** Reload the renderer during a run. Kill the core and inspect recovery. Close the desktop app with a fixture CLI running and check that no child survives. Verify installed launch on a clean Windows machine in #51. Process supervision belongs to #17.
