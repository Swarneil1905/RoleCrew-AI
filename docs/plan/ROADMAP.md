# RoleCrew AI MVP roadmap

Windows-first beta by December 24, 2026 (started November 24), built by Claude Code with the owner reviewing every PR. Work items live on the GitHub Project board; this file is the overview. The schedule is tight: about 1.5 issues per day. If Phase 3 is not done by December 17, huddle mode moves to the post-Christmas backlog.

## Decisions

- Core: .NET 10 orchestrator in its own process. UI: Electron + React/TypeScript with our own design system.
- UI direction: Workbench (dark) for the beta, with the Crew setup screen and Run Inspector. The Native light layout for analysts comes after Christmas on the same components.
- Repo: same repo, old Avalonia app moved to legacy/ as reference only.
- Platform: Windows first. macOS after the beta.
- One AI developer (Claude Code). One issue = one branch = one PR.

## Phases

| Phase | Dates | Goal | Exit test |
|---|---|---|---|
| 0. Foundations | 2026-11-24 to 2026-11-30 | New repo layout, decisions written down, protocol and event store in place, design tokens started. | A golden transcript test passes for a scripted 2-agent delegation using fake agents, in CI on Windows. |
| 1. One agent end to end | 2026-12-01 to 2026-12-07 | Electron + React app talks to the .NET core; one API agent streams into the Workbench thread with cost preview and a budget stop. | A real run against Ollama and one cloud provider, with dispatch preview, budget hard stop, pause and cancel. |
| 2. CLI agents | 2026-12-08 to 2026-12-11 | Claude Code and Codex run as agents in their own worktrees and processes, with approvals in the UI. Gemini CLI if time allows. | Claude Code edits files in a worktree while the user approves its write from the approval row; Codex runs read only. |
| 3. Crews with delegation | 2026-12-12 to 2026-12-17 | Agent registry, crew setup, main agent delegating to subagents, ledger, autonomy levels, Run Inspector (from events). | Main (Claude Code) + Researcher (Ollama) + Reviewer (Codex) complete a bug fix with a visible, replayable transcript and trace. |
| 4. Huddle mode (stretch) | 2026-12-18 to 2026-12-21 | Shared-thread huddle with a speaker selector and termination rules. Stretch: cut if behind on Dec 17. | A 3-agent huddle runs to completion and stops on max rounds or a repeated point. |
| 5. Ship Windows beta | 2026-12-22 to 2026-12-24 | Windows installer, crew templates, security checklist, README. | Unsigned Windows beta installer on GitHub Releases, smoke-tested on a clean machine. |

Design work runs as its own track inside each phase so every screen is specified before it is built.

## Phase 0: Foundations (2026-11-24 to 2026-11-30)

**Design**

- [M] Design tokens: color, type, spacing, radius, elevation
- [L] Core component specs
- [S] Agent state and approval copy guide
- [S] Pick an open-licensed icon set

**Engineering**

- [S] Move the Avalonia app and checks to legacy/ and freeze them
- [M] Set up the new repo layout
- [M] Write ADR-0001 to ADR-0006
- [L] Protocol schema with C# and TypeScript codegen
- [M] Enforce layer rules in CI
- [L] Event store: append-only events, projections and leases
- [M] FakeRuntime with scripted agents
- [M] Windows CI pipeline
- [M] Golden transcript test: scripted 2-agent delegation

## Phase 1: One agent end to end (2026-12-01 to 2026-12-07)

**Design**

- [L] Workbench app shell
- [M] Thread view with streaming log rows

**Engineering**

- [M] Electron shell with isolated renderer
- [L] Run the .NET core as a sidecar process
- [M] JSON-RPC transport over a named pipe
- [L] Port the 7 provider adapters behind IModelRuntime
- [M] Credential vault on Windows Credential Manager
- [M] Dispatch preview and budgets as a policy service
- [M] Run state machine
- [M] Pause, stop and cancel with deadlines

## Phase 2: CLI agents (2026-12-08 to 2026-12-11)

**Design**

- [M] Approval row and packet viewer
- [M] Diff view

**Engineering**

- [M] IAgentRuntime contract test suite
- [L] Codex app-server runtime
- [L] ACP runtime for Claude Code and Gemini CLI
- [M] Workspace manager: one worktree per writer
- [M] Approvals end to end

## Phase 3: Crews with delegation (2026-12-12 to 2026-12-17)

**Design**

- [L] Crew setup screen
- [M] Ledger panel
- [L] Run Inspector

**Engineering**

- [M] Agent registry: Markdown + YAML definitions
- [M] Crew definition with main agent and subagents
- [L] Delegate tool and typed artifacts
- [L] Crew MCP server
- [M] Ledger service
- [M] Autonomy levels

## Phase 4: Huddle mode (stretch) (2026-12-18 to 2026-12-21)

**Engineering**

- [M] Speaker selector for huddle mode
- [M] Termination conditions and loop detection

## Phase 5: Ship Windows beta (2026-12-22 to 2026-12-24)

**Release**

- [M] Bundle the .NET core in the Windows installer
- [M] Three crew templates
- [M] Security review and threat model
- [S] Beta release checklist and README rewrite

## Post-Christmas backlog (milestone on GitHub)

- Port legacy CheckpointA..X into acceptance specs
- Accessibility baseline and keyboard map
- Theme switch: Workbench dark and Native light
- Per-agent terminal and output panel
- OpenTelemetry GenAI spans with local export
- Debate preset for analysts
- Eval harness with failure-mode labels
- Native light layout
- Briefing Doc output view with evidence panel
- Windows code signing and auto-update
- Opt-in telemetry and crash reports
- Docs site

## Out of MVP scope

- Sales dashboard and Chart Studio (may return as an analyst crew template).
- Mission Control view, team sync, hosted runners, macOS and Linux packages.
- Paid team features (shared transcripts, SSO, policies).
