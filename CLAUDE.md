# RoleCrew AI: instructions for Claude Code

RoleCrew AI is a desktop multi-agent orchestrator. A user builds a crew from agents (API models and coding CLIs such as Claude Code, Codex and Gemini CLI), picks one main agent and its subagents, and watches, reviews and approves the conversation between them.

Claude Code is the only AI developer on this repo. The owner (Swarneil) reviews and merges every PR. These instructions replace any older note that says Codex owns planning, review or verification.

## Sources of truth

- For current ownership, the last verified build, and the next batch, read [the engineering handoff](docs/plan/ENGINEERING-HANDOFF.md).

- Work items: the GitHub Project board for this repo. One issue = one branch = one PR. Read the issue before starting.
- Plan and timeline: `docs/plan/ROADMAP.md`, plus `docs/plan/phase-N.md` for the current phase.
- Decisions: `docs/adr/` (MADR format). Do not reverse an ADR without writing a new one.
- Behavior specs: `docs/specs/` and `docs/specs/acceptance/`.
- Research notes: `docs/research/` (one page per topic, our own words, with links and license noted).
- `legacy/` holds the old Avalonia app and its checks. Reference only. Never port its file structure; port behavior through specs and tests.

## Architecture (see ADRs for detail)

- `src/core/`: .NET 10 orchestrator, runs as a separate process. Owns every file, network, process and secret operation.
- `src/app/`: Electron shell + React/TypeScript UI. The renderer runs with context isolation on and Node integration off. The UI talks to the core only through the generated protocol client.
- `schema/`: the single protocol schema. C# and TypeScript types are generated from it. Never hand-edit generated files.
- Layer rules are enforced in CI: the domain layer has no IO; the UI never imports Node APIs, file system or network code; runtime adapters implement one `IAgentRuntime` interface and pass the shared contract suite.
- Each agent runtime (Codex app-server, ACP agents, API models) runs behind its adapter in its own process, so one failing agent cannot take down the app.
- One writer per git worktree. Advisors are read only.
- UI uses our own design tokens and components (`src/app/design/`). Do not add a third-party theme or component kit.

## How to work a slice

1. Read the issue, the relevant spec and ADRs. If the issue has no acceptance criteria, stop and ask.
2. Write or update the plan in the issue or `docs/plan/` if the slice is bigger than a day.
3. Tests first: unit, contract or golden transcript tests that fail.
4. Implement the smallest change that passes.
5. Run a fresh-context review (code-reviewer subagent) on the diff against the issue and spec. Fix findings.
6. CI must be green. Open a PR with "Closes #N", what changed, how it was tested, and anything left undone.
7. Never push to `main`, release, or change CI secrets unless the owner asks.

## Token budget (Claude Pro limits)

- Use Opus for planning and architecture. Use Sonnet for implementation and tests.
- One issue per session, then `/clear`.
- Run builds and tests with quiet output that prints only failures.
- Do not read whole large files when a search or a line range will do.
- Do not install the full ECC plugin set. Use only the planner, tdd-guide and code-reviewer agents and the C# and TypeScript rules.


## Writing

- User-facing copy names real state and an action the user can take ("Lead wants to write 2 files"), never engine internals ("Role not recorded").
- Agent states: Idle, Thinking, Working, Waiting for you, Blocked, Done, Failed.
- No sample or fake activity in production builds.
