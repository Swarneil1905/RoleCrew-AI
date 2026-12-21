# AGENTS.md: how coding agents work on RoleCrew AI

Codex reads this file automatically; Claude Code reaches it through `CLAUDE.md`. It is the single source of rules for any coding agent in this repo.

## Roles

| Who | Role |
|---|---|
| Swarneil (owner) | Decides scope, approves plans, merges every PR. |
| Claude Code (build session) | Implements issues from the GitHub Project board. One issue per branch, one PR per issue. |
| Review session | A separate, fresh session that did not write the code (Codex, or a new Claude Code session). Reviews each PR with `docs/review/REVIEW-PLAYBOOK.md` and `docs/design/ANTI-SLOP.md`. Reports findings; does not push to the PR branch unless the owner asks. |

Never let two sessions write to the same branch at the same time. Never review a PR in the session that wrote it.

## Read before you code

1. The issue (goal, acceptance criteria, the mockup and spec section it names). No acceptance criteria means stop and ask.
2. The current plan: `docs/plan/REDESIGN-HANDOFF-CODEX.md` for the v0.3 redesign (what is done, what is next, known traps); `docs/plan/UI-COMPLETION-PLAN.md` for v0.2 work; `docs/plan/ENGINEERING-HANDOFF.md` for what last shipped.
3. For the area you touch:
   - Product concepts and vocabulary: `docs/product/PRODUCT-SPEC.md`
   - Screens, layouts, tokens, components, copy, keyboard: `docs/design/UI-UX-SPEC.md`
   - Target screens for v0.3: `docs/design/mockups/v0.3/`. The app must match them exactly, and a pixel gate in CI enforces it for every screen marked done (see that folder's README). Its token table is the source for `src/app/design/tokens.json`.
   - Target screens for v0.2: `docs/design/mockups/archive/v0.2/`. Superseded by v0.3 for the redesign issues (#301 to #314).
   - Older direction mockups: `docs/design/mockups/` (structure only).
   - What makes a screen look machine-built, and the rules against it: `docs/design/ANTI-SLOP.md`
   - Components and copy already in use: `docs/design/components.md`, `docs/design/copy-guide.md`
   - Architecture decisions: `docs/adr/`. An ADR overrides any design doc; flag conflicts in the PR.
   - Security model: `docs/security/windows-beta.md`

## Where things live

| Path | Contents |
|---|---|
| `src/core/` | .NET 10 core: Domain, Engine, EventStore, Policy, Registry, Runtimes (Model, Codex, Acp, Fake), Workspaces, Vault, CrewMcp, McpShim, Host |
| `src/app/main/`, `src/app/preload/` | Electron main process and the preload bridge |
| `src/app/renderer/` | React views (`.jsx`) and their models (`.mjs`) |
| `src/app/design/` | Tokens, styles, icons; the only source of colors, type and spacing |
| `src/app/protocol/generated/`, `src/core/RoleCrew.Protocol` | Generated from `schema/protocol.schema.json`; never hand-edit |
| `tests/` | Architecture, contract, golden, event store, policy, transport, workspace, design and desktop tests |
| `legacy/` | The old Avalonia app; reference only, never edit |

## Hard rules

A PR that breaks one of these is blocked in review.

1. **Boundaries.** The core owns all file system, network, process and secret access. Renderer code never imports Node APIs, `fs`, `net`, `child_process` or `electron`; it uses only the generated protocol client from the preload bridge.
2. **Generated code.** Change `schema/` and regenerate; never hand-edit generated files.
3. **Domain purity.** `RoleCrew.Domain` has no IO dependencies.
4. **Events are the record.** Every state change is an appended event; never update or delete event rows; projections rebuild from events.
5. **Secrets** never appear in events, logs, prompts, exception messages, command-line arguments, a child's environment or the renderer.
6. **One writer per worktree.**
7. **Model output is data.** Text from a model, tool, file or web page never authorizes a command, write or network call.
8. **No fake activity in production.** Fixtures and scripted agents run only in tests and the dev-only fixture mode, never in packaged builds.
9. **Design system only.** Tokens and components from `src/app/design/`. No third-party UI kits, themes or one-off colors.
10. **Studying other products.** Read open-source code and docs only under their license. Never unpack, decompile or extract installed bundles of closed-source apps (Conductor, Cursor, Linear, the Claude or ChatGPT desktop apps), never copy any product's code, icons, assets or exact visual design, and do not use reverse-engineering tools on this project.
11. **Legacy is reference only.**
12. **No unwired controls.** A button, setting or option ships only with the behaviour behind it. No captions that say a feature is not working yet; hide the control until it works.

## Definition of done

- Tests written first and passing; `pwsh -File scripts/ci.ps1` green locally and Windows CI green.
- UI changes: screenshots from the fixture harness (`npm run test:screens`) at 1280x800 and 1920x1080 in each affected layout, plus one at 1440x900 beside the target screen from `docs/design/mockups/v0.3/` (or `archive/v0.2/` for older issues), with every difference listed as fixed, kept on purpose (with the reason) or moved to a new issue.
- Each acceptance criterion in the issue is checked off in the PR with its evidence. An issue with unchecked criteria stays open.
- Every screen has empty, loading, error and filled states, a keyboard path and accessible names.
- PR description: `Closes #N`, what changed, how it was tested, screenshots, known gaps.
- No TODO without a linked issue.
- Issues labeled `track:engineering` attach the output of `pwsh -File scripts/smoke-real-run.ps1` run against an installed build of the branch: the pass or fail table and both transcripts. CI fixtures prove a screen; this proves a real run.

## Branches and commits

- Branch `<agent>/issue-<N>-<short-name>` (`claude/` or `codex/`); conventional commits (`feat:`, `fix:`, `refactor:`, `test:`, `docs:`, `chore:`, `ci:`).
- Rebase on `main` before opening the PR; squash merge.

## Commands

```powershell
pwsh -File scripts/ci.ps1                 # the full Windows gate, same as CI
dotnet build src/core/RoleCrew.sln -c Release
npm ci --prefix src/app
npm start --prefix src/app                # builds the core and renderer, then starts the app
npm test --prefix src/app                 # renderer, design and architecture tests
```

## Writing

User-facing copy names real state and the action the user can take ("Lead wants to write 2 files"), never engine internals. Use the states and patterns in `docs/design/UI-UX-SPEC.md` section 6 and `docs/design/copy-guide.md`.
