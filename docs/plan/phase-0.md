# Phase 0: Foundations (2026-11-24 to 2026-11-30)

Goal: New repo layout, decisions written down, protocol and event store in place, design tokens started.

Exit test: A golden transcript test passes for a scripted 2-agent delegation using fake agents, in CI on Windows.

## Suggested order

1. Move legacy, set up the layout, write the ADRs (decisions before code).
2. Schema and codegen, then layer rules in CI.
3. Event store and FakeRuntime, then the golden transcript test.
4. Port acceptance specs from legacy checks in parallel with 3.
5. Design tokens, components, copy, accessibility and icons run alongside; tokens must land before Phase 1 UI work.

## Issues

### Move the Avalonia app and checks to legacy/ and freeze them (engineering, S)

Keep the old app as a behavior reference without letting it shape the new structure.

Acceptance criteria:

- [ ] apps/* moves to legacy/ with history preserved (git mv)
- [ ] legacy/README.md says it is reference only and how to run it
- [ ] CI no longer builds legacy by default; a manual workflow can
- [ ] Sales dashboard and Chart Studio are documented as out of MVP scope

### Set up the new repo layout (engineering, M)

Domain-driven layout for the core, app, schema and docs.

Acceptance criteria:

- [ ] src/core (.NET 10 solution: Domain, Engine, EventStore, Runtimes, Policy, Workspaces, Registry, Host)
- [ ] src/app (Electron main, preload, React renderer)
- [ ] schema/, docs/adr, docs/specs, docs/plan, docs/research, evals/
- [ ] Root README describes layout and how to build each part

### Write ADR-0001 to ADR-0006 (engineering, M)

Record the irreversible decisions before code depends on them.

Acceptance criteria:

- [ ] 0001 Electron shell with isolated renderer
- [ ] 0002 .NET 10 core as a separate process
- [ ] 0003 Append-only event store with projections and leases
- [ ] 0004 IAgentRuntime adapter interface, one process per runtime
- [ ] 0005 JSON-RPC over named pipe, AG-UI event shapes, schema-generated types
- [ ] 0006 OpenTelemetry GenAI spans, local export by default

### Protocol schema with C# and TypeScript codegen (engineering, L)

One versioned schema generates both sides of the core/UI boundary.

Acceptance criteria:

- [ ] Schema covers runs, turns, messages, handoffs, approvals, ledger, usage events
- [ ] Codegen produces C# records and TS types in CI; generated files are not hand-edited
- [ ] A version field and a compatibility test reject mismatched clients
- [ ] Round-trip test: C# serializes, TS parses, and back

### Enforce layer rules in CI (engineering, M)

Make the architecture impossible to erode quietly.

Acceptance criteria:

- [ ] Domain project references no IO packages (architecture test)
- [ ] Renderer code cannot import Node, fs or net (lint rule)
- [ ] Runtimes depend only on the IAgentRuntime contract
- [ ] CI fails with a clear message when a rule is broken

### Event store: append-only events, projections and leases (engineering, L)

Port the durable-run ideas from legacy into a clean store.

Acceptance criteria:

- [ ] events table (run_id, seq, type, actor, payload, causation_id, correlation_id, ts) in SQLite WAL
- [ ] Projections for threads, ledger, costs and approvals rebuild from events
- [ ] Attempt leases with expiry; a write of unknown outcome is never replayed without reconciliation
- [ ] Kill-and-restart test resumes without duplicating accepted work

### FakeRuntime with scripted agents (engineering, M)

Deterministic agents for tests, demos and CI with zero spend.

Acceptance criteria:

- [ ] Scripted responses, tool calls and failures (timeout, 429, malformed tool call)
- [ ] Injected clock and ID generator
- [ ] Implements IAgentRuntime and passes the contract suite

### Windows CI pipeline (engineering, M)

Fast, quiet CI as the hard gate for every PR.

Acceptance criteria:

- [ ] Build core and app, unit, contract and golden tests on windows-latest
- [ ] Output shows failures only
- [ ] Locked restore for NuGet and npm
- [ ] Required check on main

### Golden transcript test: scripted 2-agent delegation (engineering, M)

The Phase 0 exit test and the regression net for conversation logic.

Acceptance criteria:

- [ ] A scripted main agent delegates to a scripted subagent through the engine
- [ ] The resulting event log matches a committed snapshot byte for byte
- [ ] Changing the snapshot requires an explicit update command

### Design tokens: color, type, spacing, radius, elevation (design, M)

Our own token set for the Workbench (dark) and Native (light) themes.

Acceptance criteria:

- [ ] Tokens in one JSON file, exported to CSS variables
- [ ] Dark and light themes; every text pair meets WCAG 2.2 AA contrast
- [ ] Type scale, 4px spacing grid, radius and elevation levels
- [ ] Status colors also differ in lightness, not hue only

### Core component specs (design, L)

Define the 15 components every screen is built from.

Acceptance criteria:

- [ ] Button, input, select, tabs, table, tree row, status dot, keyboard hint, message bar, approval row, log row, diff view, panel, status bar, tooltip
- [ ] Each has states (hover, focus, disabled, busy), sizes and keyboard behavior
- [ ] Specs live in docs/design/components.md

### Agent state and approval copy guide (design, S)

Copy that names real state and the next action.

Acceptance criteria:

- [ ] States: Idle, Thinking, Working, Waiting for you, Blocked, Done, Failed with when to use each
- [ ] Approval copy pattern: who, what, where, cost, why you are asked
- [ ] Error copy names the action the user can take

### Pick an open-licensed icon set (design, S)

One consistent icon family with a license that allows shipping.

Acceptance criteria:

- [ ] Icon set chosen and license recorded
- [ ] Icon component wraps it; no inline ad hoc SVGs in screens
