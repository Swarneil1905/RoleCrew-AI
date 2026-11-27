# ADR-0001 · Isolate the React renderer in Electron

Recorded November 27, 2026 from the approved Windows beta design.

The Workbench needs interactive views of the same run, including a thread, a diff and a trace. The beta also displays untrusted text from models, tools and repositories. Rendering that text must never grant it desktop privileges.

**Decision.** Electron main owns the desktop window and lifecycle. Run the React renderer with sandboxing and context isolation enabled and Node integration disabled. A preload script exposes the generated, allowlisted protocol client. Keep Electron objects, filesystem access and credentials outside the page. Render model and tool text as data.

**Trade-off.** This adds a JavaScript runtime to the distribution. Reusing the Avalonia shell would preserve the old UI architecture. Tauri would add a Rust toolchain alongside .NET and the web renderer. Electron lets the team deliver the Workbench mockup using React while retaining a separate core.

**How to verify.** Launch the real desktop page and verify it cannot access Node globals. When the bridge lands, try an unlisted method and confirm that main rejects it before any core call. The production shell is tracked in #16 and the bridge in #18. See [ADR-0005](0005-local-protocol.md).
