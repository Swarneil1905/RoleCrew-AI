# UI completion plan (v0.2)

Owner: Swarneil. Builder: Codex (build sessions), reviewed by a fresh Codex review session. Written November 28, 2026.

## 1. Short answer

The Workbench, Crew setup and Run Inspector **were in the beta** (issues #24, #42 and #44; PRs #78, #98 and #100). The Native light layout was planned for after the beta (#49) but was built early (PR #105). All four exist in the code, but as minimal versions that don't match the designs:

| Screen | What the design calls for | What shipped in v0.1 | Why you don't see it |
|---|---|---|---|
| Workbench | Activity bar, grouped runs sidebar with the crew, per-run tabs (Thread, Diff, Ledger, Inspector), split view, trace and checks panel, informative status bar, command palette | Activity bar (4 items), flat run list, one tab per run showing the thread with the ledger beside it, diff in an overlay, 200px bottom panel, basic status bar, no command palette | It is the app frame, but it is thin enough that it reads as a form-based app, not the IDE-style workbench in the mockup |
| Crew canvas | Agent library, main agent and subagents as connected cards, inspector with full per-agent settings | A form: agent rows with "Set main" and "Add subagent" buttons, crew fields, four per-agent fields | There is no canvas; the screen is under **Crews** in the activity bar |
| Run Inspector | Full tab: run stats, span tree with timeline, details pane, run checks, export and replay | A span list with details inside the bottom panel's **Trace** tab | Only visible after opening a run, inside a 200px panel |
| Native layout | Separate analyst layout: labeled navigation, command bar, runs table with step, spend and updated columns, detail pane with message bar and pivot tabs | The light theme switches the Workbench to a runs table (goal, state, crew, events) beside the run detail | It is only reachable through **Settings → Appearance → Native light**; the default **Follow system** stays dark on a dark Windows install |

### What I found when testing v0.1

I built the current renderer from `main` (#114) and drove every screen with recorded data. Screenshots are in `docs/plan/v0.1-screens/`. Beyond the four screens above:

| Area | Today | Effect |
|---|---|---|
| Models and providers | No screen. `connections.list/add/test/remove`, `system.checks` and `workspaces.*` are in the protocol but not implemented in the core; only `connections.setKey` works | Cloud providers and OpenRouter can't be set up from the app, although the core can call all seven providers |
| Choosing a model | New run asks for a typed Ollama model name; runs start as `ollama:<model>`; crew files only allow `ollama`, `acp` or `codex` | A crew cannot use GPT, Claude, Gemini or OpenRouter models |
| Local models | No view; users run `ollama pull` in a terminal | Open-source models are hard to get started with |
| CLI agents | Readiness of Claude Code, Codex and Gemini CLI is only discovered when a run fails | Confusing first runs |
| Settings | One Appearance dropdown (which also switches layout), Reset layout, a diagnostics checkbox | Doesn't read as a finished product |
| New run | Typed model name, typed workspace path, an "Analyst debate" button beside a separate Crew dropdown | Slow and error-prone |
| Talking to the crew | No composer in the thread; `runs.postMessage` and `runs.reconcile` are unimplemented | The owner can approve but cannot guide the crew mid-run or resolve an interrupted run |
| Identity | Agents and models are plain text ids everywhere | Hard to tell at a glance which model is which |

Stage UM fixes these. It runs alongside U1 because it touches different files (core connections and models, the Models and Settings screens, New run).

## 2. Root cause

The design package (`AGENTS.md`, `UI-UX-SPEC.md`, the mockups and the product spec) written on November 27 was never committed. It was lost from the working folder when branches moved, so Codex built every UI issue from the issue text alone. The issue text named the screens but not their layout, so Codex built the smallest version that met each issue's acceptance criteria, and its reviews passed against those criteria.

Two fixes prevent a repeat:
1. The design package is now part of this change: `AGENTS.md`, `docs/design/UI-UX-SPEC.md`, `docs/design/mockups/`, `docs/product/PRODUCT-SPEC.md` and this plan. **Commit it before starting any issue below.**
2. Every issue below names the mockup and spec section it must match, and requires screenshots from the fixture harness (UI-03) in the PR. A UI PR without screenshots is incomplete.

## 3. What does not change

The backend shipped as designed: the core's projects, event store, policy, runtimes, Crew MCP server and protocol match `BACKEND-DESIGN.md` and the ADRs in `docs/adr/`. The core changes in this plan fill gaps rather than redesign anything: UI-04 (run summaries), UI-21 (connections and setup checks that the protocol already declares), UI-22 and UI-23 (model catalog, any model for any agent), UI-24 (Ollama downloads) and UI-32 (posting messages and reconciliation). Tokens, fonts and icons from PRs #67 to #70 stay; the spec's values are already in `src/app/design/tokens.css`.

## 4. UI architecture changes

```mermaid
flowchart TB
  state["navigation.js reducer<br/>section, open runs, sub-tab, split, panel tab"]
  layoutState["layout state v2<br/>layout: workbench | native<br/>theme: system | dark | light"]
  commands["commands.js registry<br/>menu, palette, shortcuts"]
  subgraph Frame["frame/ (shared pieces)"]
    TitleBar --- ActivityBar --- RunsSidebar --- EditorArea --- BottomPanel --- StatusBar
  end
  subgraph Views["views/ (shared by both layouts)"]
    Thread --- Diff --- Ledger --- Inspector --- CrewCanvas --- ReviewInbox --- Agents --- Briefing
  end
  WL[WorkbenchLayout] --> Frame
  NL[NativeLayout] --> Frame
  Frame --> Views
  state --> WL
  state --> NL
  layoutState --> WL
  layoutState --> NL
  commands --> TitleBar
```

- **Layout and theme are separate settings.** Layout picks the frame (Workbench or Native); theme picks colors. Both layouts render the same views from the same events.
- **One navigation reducer** (`renderer/navigation.js`) holds which section, which runs are open, which sub-tab and split. Both layouts read it.
- **One command registry** (`renderer/commands.js`) defines every action once; the menu, the command palette and keyboard shortcuts call it.
- **Views are layout-agnostic.** Thread, Diff, Ledger, Inspector, Crew canvas, Review inbox, Agents and Briefing render the same content in either layout; only the frame around them differs.
- **Provider marks** identify models everywhere (crew cards, pickers, sidebar, Models screen). They are each company's official mark, used as their brand guidelines allow, with the source recorded; otherwise a neutral monogram.
- **One model picker** is used in New run, the crew inspector and the Agents view, fed by the core's model catalog.
- **Fixture mode for screens** (dev and test only) gives every PR real screenshots with realistic data and never ships in a packaged build.

## 5. Schedule

| Stage | Dates | Issues | Exit |
|---|---|---|---|
| U0 Foundations | 2026-11-30 to 2026-12-01 | UI-01, UI-02, UI-03, UI-04 | Layouts switch independently of theme; navigation reducer in place; fixture screenshots in CI; run summaries carry spend, step and agents |
| UM Models, providers and settings | 2026-12-02 to 2026-12-08 | UI-21, UI-22, UI-23, UI-24, UI-25, UI-26, UI-27, UI-28, UI-29, UI-30, UI-31, UI-32 | Providers, keys, local models and CLI agents managed in the app; any agent can use any configured model; new Settings; model picker; New run without typing model names or paths; thread composer |
| U1 Workbench frame | 2026-12-02 to 2026-12-06 | UI-05, UI-06, UI-07, UI-08, UI-09, UI-10, UI-11, UI-12, UI-13 | Workbench matches `mockups/05-workbench` structure: palette, grouped sidebar, per-run tabs, diff and ledger tabs, panel, status bar, Review and Agents |
| U2 Run Inspector | 2026-12-07 to 2026-12-09 | UI-14 | Inspector tab matches `mockups/07-run-inspector` |
| U3 Crew canvas | 2026-12-10 to 2026-12-13 | UI-15, UI-16 | Crew screen matches `mockups/03-crew-setup` with full per-agent settings |
| U4 Native layout | 2026-12-14 to 2026-12-17 | UI-17, UI-18 | Native layout matches `mockups/06-native-light`; first-launch layout choice |
| U5 Visual QA and release | 2026-12-18 to 2026-12-19 | UI-19, UI-20 | Visual and accessibility QA passed; v0.2 released |

UM runs in parallel with U1 (different files). Codex shipped 56 PRs in the beta push, so these dates have slack. If a stage finishes early, start the next one; do not start U4 before UI-02 and UI-04 are merged.

```mermaid
flowchart LR
  UI01["UI-01 Separate layout from theme"]
  UI02["UI-02 Split the Workbench into frame com"]
  UI03["UI-03 Add a UI fixture mode and screensh"]
  UI04["UI-04 Extend run summaries and add cross"]
  UI05["UI-05 Command palette and title bar menu"]
  UI06["UI-06 Grouped runs sidebar with the acti"]
  UI07["UI-07 Per-run tabs: Thread, Diff, Ledger"]
  UI08["UI-08 Diff tab"]
  UI09["UI-09 Ledger tab"]
  UI10["UI-10 Bottom panel: Trace summary, run c"]
  UI11["UI-11 Status bar items"]
  UI12["UI-12 Review inbox and Agents views"]
  UI13["UI-13 Complete the keyboard map"]
  UI14["UI-14 Run Inspector as a full tab"]
  UI15["UI-15 Crew canvas layout"]
  UI16["UI-16 Crew inspector fields and validati"]
  UI17["UI-17 Native layout: navigation pane, co"]
  UI18["UI-18 First-launch layout choice and Hom"]
  UI19["UI-19 Visual and accessibility QA pass"]
  UI20["UI-20 Release v0.2 with the completed UI"]
  UI21["UI-21 Implement provider connections and"]
  UI22["UI-22 Model catalog with capabilities an"]
  UI23["UI-23 Let any agent use any configured m"]
  UI24["UI-24 Download and remove local models t"]
  UI25["UI-25 Provider marks"]
  UI26["UI-26 Settings redesign"]
  UI27["UI-27 Models and providers screen"]
  UI28["UI-28 Local models screen (Ollama)"]
  UI29["UI-29 CLI agents screen"]
  UI30["UI-30 Model picker"]
  UI31["UI-31 New run redesign"]
  UI32["UI-32 Thread composer and reconciliation"]
  UI02 --> UI05
  UI02 --> UI06
  UI04 --> UI06
  UI02 --> UI07
  UI07 --> UI08
  UI07 --> UI09
  UI07 --> UI10
  UI04 --> UI10
  UI04 --> UI11
  UI02 --> UI12
  UI04 --> UI12
  UI25 --> UI12
  UI05 --> UI13
  UI07 --> UI13
  UI07 --> UI14
  UI04 --> UI14
  UI02 --> UI15
  UI25 --> UI15
  UI30 --> UI15
  UI15 --> UI16
  UI23 --> UI16
  UI30 --> UI16
  UI01 --> UI17
  UI02 --> UI17
  UI04 --> UI17
  UI17 --> UI18
  UI05 --> UI19
  UI06 --> UI19
  UI08 --> UI19
  UI09 --> UI19
  UI10 --> UI19
  UI11 --> UI19
  UI12 --> UI19
  UI13 --> UI19
  UI14 --> UI19
  UI16 --> UI19
  UI18 --> UI19
  UI26 --> UI19
  UI27 --> UI19
  UI28 --> UI19
  UI29 --> UI19
  UI31 --> UI19
  UI32 --> UI19
  UI19 --> UI20
  UI21 --> UI22
  UI22 --> UI23
  UI21 --> UI24
  UI01 --> UI26
  UI02 --> UI26
  UI21 --> UI27
  UI22 --> UI27
  UI25 --> UI27
  UI24 --> UI28
  UI27 --> UI28
  UI21 --> UI29
  UI25 --> UI29
  UI22 --> UI30
  UI25 --> UI30
  UI23 --> UI31
  UI30 --> UI31
  UI07 --> UI32
```

## 6. Issues

## Stage U0: Foundations (2026-11-30 to 2026-12-01)

### UI-01 Separate layout from theme

Stage U0 (Foundations) · area `foundation` · size M · depends on: none

**Goal.** Make Workbench and Native two layouts the user can switch between, independent of dark or light theme.

**Today.** `workbench-state.js` stores one `theme` value; choosing `light` in Settings also switches to the analyst layout (`analyst = layout.theme === 'light'` in `Workbench.jsx`). With the default `system` theme on a dark Windows install, the Native layout never appears.

**Scope**

- Layout state `{ version: 2, layout: 'workbench' | 'native', theme: 'system' | 'dark' | 'light', ... }`; migrate v1 (`theme: 'light'` becomes `layout: 'native', theme: 'light'`).
- Layout switch in the title bar (segmented control: Workbench | Native) and in Settings; theme stays in Settings.
- Native defaults to the light theme the first time it is chosen; the user can still pick dark.
- Command palette entries (added in UI-05): 'Switch to Workbench layout', 'Switch to Native layout'.

**Acceptance criteria**

- [ ] Both layouts reachable in one click from the title bar on every screen.
- [ ] Every theme works with every layout (4 combinations) and passes the contrast tests in `tests/design`.
- [ ] Unit tests for the v1 to v2 migration and for invalid stored values.
- [ ] Screenshots of the 4 combinations attached to the PR.

### UI-02 Split the Workbench into frame components and a view reducer

Stage U0 (Foundations) · area `foundation` · size M · depends on: none

**Goal.** Give both layouts one navigation model so new views (per-run tabs, Review, Agents) don't keep growing one file.

**Today.** `Workbench.jsx` (210 lines, several over 300 characters) holds navigation, polling, layout, keyboard handling and both layouts.

**Scope**

- `renderer/frame/`: `TitleBar.jsx`, `ActivityBar.jsx`, `RunsSidebar.jsx`, `EditorArea.jsx`, `BottomPanel.jsx`, `StatusBar.jsx`.
- `renderer/navigation.js`: a pure reducer for `{ section, openRuns: [{ runId, tab }], activeRunId, panelTab, split }` with actions (openRun, closeRun, selectTab, toggleSplit, setSection). Persist open runs per profile.
- Layouts (`layouts/WorkbenchLayout.jsx`, `layouts/NativeLayout.jsx`) compose the same frame pieces and views.
- No behavior change in this PR except bug fixes found while splitting.

**Acceptance criteria**

- [ ] Reducer has unit tests for every action, including closing the active run and restoring after restart.
- [ ] Existing desktop tests pass unchanged.
- [ ] No renderer file over 250 lines; no line over 160 characters (lint rule added).

### UI-03 Add a UI fixture mode and screenshot tests

Stage U0 (Foundations) · area `foundation` · size M · depends on: none

**Goal.** Let every UI PR show real screens with realistic data, and let reviewers compare them with the mockups.

**Today.** Desktop tests start the real core; there is no way to put the UI into a known, data-rich state for screenshots.

**Scope**

- Dev and test only: launching with `--fixture <name>` starts the core against a scripted profile built from FakeRuntime runs (no network, no keys). Never available in packaged builds (build-time flag plus a test that the packaged app rejects it).
- Fixtures: `bug-fix-waiting` (3 agents, approval open, diff pending), `analyst-debate-done`, `empty-profile`, `core-offline`.
- Playwright-for-Electron test that opens each screen in each layout at 1280x800 and 1920x1080 and saves PNGs as CI artifacts under `artifacts/ui-screens/`.
- Document the fixture list and how to add one in `docs/design/fixtures.md`.

**Acceptance criteria**

- [ ] `npm run test:screens` produces the screenshot set locally and in Windows CI.
- [ ] Packaged build check proves `--fixture` is ignored.
- [ ] Every later UI issue attaches screens from this harness.

### UI-04 Extend run summaries and add cross-run approvals for the UI

Stage U0 (Foundations) · area `core` · size M · depends on: none

**Goal.** Give the sidebar, runs table, status bar and Review inbox the data the designs show.

**Today.** `RunSummary` has only runId, crewId, goal, state and lastSeq. The designs need spend, step, update time, crew name, branch and agent states.

**Scope**

- Schema: `RunSummary` gains `crewName`, `createdAt`, `updatedAt`, `spentUsd` (nullable when unknown), `budgetUsd`, `stepLabel` (for example '3 of 5' or 'Round 4'), `pendingApprovals`, `worktreeBranch` (nullable), `agents: [{ agentId, name, runtime, kind, state, writes }]`. Bump `protocolVersion` minor.
- Core projections fill these from events; no new writes outside the event path.
- `approvals.list` accepts no `runId` to return pending approvals across all runs, newest first.
- Regenerate C# and TypeScript; update golden transcripts only if the event log changes (it should not).

**Protocol change.** RunSummary v2 fields; approvals.list without runId.

**Acceptance criteria**

- [ ] Projection rebuild test: dropping and replaying events gives identical summaries.
- [ ] Unknown spend stays `null` and the UI shows 'Price unknown', never $0.00.
- [ ] Contract test for `approvals.list` without `runId`.

## Stage UM: Models, providers and settings (2026-12-02 to 2026-12-08)

### UI-21 Implement provider connections and setup checks in the core

Stage UM (Models, providers and settings) · area `core` · size M · depends on: none

**Goal.** Make the connection methods that already exist in the protocol actually work, and report what is installed on this computer.

**Today.** `connections.list`, `connections.add`, `connections.test`, `connections.remove`, `system.checks`, `workspaces.open` and `workspaces.status` are in `schema/protocol.schema.json` but not implemented in `RoleCrew.Host/HostMethods.cs`; calls throw 'RPC method is not implemented.' Only `connections.setKey` works. `ModelRuntime` already knows seven providers and can list models.

**Scope**

- Implement `connections.list/add/test/remove` over a `connections` projection (events `connection.added`, `connection.removed`, `connection.tested`). Seed one Ollama connection at `http://localhost:11434` on first run.
- `connections.test` calls the provider's model-list endpoint with the stored key and returns reachable, model count and a message that names the fix ('OpenAI rejected the key. Replace it in Models.').
- `system.checks` returns rows for Ollama (reachable, version), Git, Claude Code, Codex and Gemini CLI (found on PATH, version, signed in where the CLI can report it), each with status found, missing or needs sign-in, and the fix.
- `workspaces.open` validates a folder path chosen by the user (exists, is a Git repo or plain folder) and records it; `workspaces.status` reports branch and dirty state.
- Removing a connection deletes its key from Windows Credential Manager after a confirm event.

**Protocol change.** Implements existing methods; adds events connection.added, connection.removed, connection.tested.

**Acceptance criteria**

- [ ] Every method in `connections.*`, `system.checks` and `workspaces.*` has a contract test; none throws 'not implemented'.
- [ ] Keys never appear in events, logs or results (redaction test).
- [ ] A connection with a bad key reports `provider.auth` with the fix text.

### UI-22 Model catalog with capabilities and prices

Stage UM (Models, providers and settings) · area `core` · size M · depends on: UI-21

**Goal.** Give the UI a real list of models per provider, with what each can do and what it costs.

**Today.** Runs take a typed Ollama model name. There is no way to list models for a connection, and prices are unknown unless hand-entered in code.

**Scope**

- New `models.list { connectionId? }` returning per model: id, display name, provider, local or cloud, context window, supports tools, supports vision, input and output price per million tokens with `priceSource` (provider API, bundled table with date, user-entered, unknown), and enabled flag.
- Sources: Ollama `/api/tags` (size, family, quantization); OpenRouter's model list (includes pricing and context); OpenAI-compatible and Anthropic model lists. Prices the provider does not publish through its API come from a bundled, dated price table in `src/core/RoleCrew.Policy/prices.json`, or stay unknown.
- `models.setEnabled` (hide models the user does not want in pickers) and `prices.set` (user-entered price for a model, recorded as an event).
- Cache the catalog per connection; refresh on `connections.test` and on demand.

**Protocol change.** New models.list, models.setEnabled, prices.set.

**Acceptance criteria**

- [ ] Unknown prices are returned as unknown, never as zero.
- [ ] Contract tests with recorded model-list responses for each provider family.
- [ ] OpenRouter models carry their provider prefix (for example `anthropic/...`) so the UI can show the right mark.

### UI-23 Let any agent use any configured model

Stage UM (Models, providers and settings) · area `core` · size M · depends on: UI-22

**Goal.** Remove the Ollama-only limit so a crew can mix local and cloud models.

**Today.** `runs.start` is called with `crewId: 'ollama:<model>'`; the crew schema's runtime enum is `ollama | acp | codex`.

**Scope**

- Crew and agent schema: runtime `model` (any HTTP provider) with `connection` and `model` fields; keep `ollama` as an alias that maps to the seeded Ollama connection. `acp` and `codex` unchanged.
- `runs.start` takes `{ crewId, workspaceId, goal, overrides?: [{ agentId, connectionId, model }] }`; remove the `ollama:` prefix convention with a compatibility shim for one release.
- Dispatch preview shows provider, model, local or cloud, and price source.
- Update the three shipped templates so they work with any configured model (default to the Ollama connection when present).

**Protocol change.** StartRun gains overrides; crew schema gains runtime model with connection and model.

**Acceptance criteria**

- [ ] Golden transcript with a mixed crew: Ollama researcher and a scripted OpenAI-compatible lead.
- [ ] Old crew files with `runtime: ollama` still load.
- [ ] Registry validation errors name the missing connection and the fix.

### UI-24 Download and remove local models through Ollama

Stage UM (Models, providers and settings) · area `core` · size S · depends on: UI-21

**Goal.** Let users get open-source models without leaving RoleCrew.

**Today.** Users must run `ollama pull` in a terminal and type the model name.

**Scope**

- `ollama.pull { model }` calls Ollama's pull API on the local connection and streams progress as events (`model.pull_progress`, `model.pull_completed`, `model.pull_failed`); cancellable.
- `ollama.remove { model }` after a confirm.
- Only the local Ollama connection; no other download path. The user starts every download.

**Protocol change.** New ollama.pull, ollama.remove and pull progress events.

**Acceptance criteria**

- [ ] Progress reaches the UI within 1s of Ollama reporting it; cancel stops the pull.
- [ ] Disk-space and network errors map to messages with a fix.

### UI-25 Provider marks

Stage UM (Models, providers and settings) · area `ui` · size S · depends on: none

**Goal.** Show each provider's mark next to its models, so users recognize GPT, Claude, Gemini and the rest at a glance.

**Today.** Agents and models are shown as plain text ids.

**Scope**

- `ProviderMark` component in `src/app/design/` (16, 20 and 24px) for Ollama, OpenAI, Anthropic, Google Gemini, OpenRouter, DeepSeek, Moonshot (Kimi), plus Claude Code, Codex and Gemini CLI.
- Use each company's official mark only from its own published brand or press kit, following its brand guidelines (no recoloring, stretching or combining; nominative use only, never implying endorsement). Record the source URL, date retrieved and guideline link for each in `src/app/brand/providers/NOTICE.md`.
- Where a guideline does not allow this use, or no official asset exists, use a neutral monogram tile (two letters, `bg.raised`, `text.secondary`) instead. Never draw a look-alike.
- OpenRouter models show the underlying provider's mark with a small 'via OpenRouter' label.

**Acceptance criteria**

- [ ] Every mark has a NOTICE entry; the owner signs off the list in the PR.
- [ ] Marks have accessible names ('OpenAI', 'Anthropic') and never carry meaning alone; the provider name is always nearby.
- [ ] Screenshot of the full set at each size in both themes.

### UI-26 Settings redesign

Stage UM (Models, providers and settings) · area `settings` · size M · depends on: UI-01, UI-02

**Goal.** Replace the single-dropdown Settings page with a structured settings screen like mature desktop apps have.

**Today.** Settings has an Appearance dropdown, a Reset layout button and a diagnostics checkbox.

**Scope**

- Layout: left category list, right content; a search box that filters settings across categories.
- Each setting is a row: label and one-line description on the left, the control on the right; rows grouped under section headings with 1px separators, not cards.
- Categories: General (start-up view, default workspace, confirm before stop), Appearance (layout with Workbench and Native preview thumbnails, theme with previews, density, reset layout), Runs and approvals (default autonomy, default run and crew budgets, ask before cloud calls), Privacy and data (what stays local, diagnostics, export and delete run history), Updates (version, check now, channel), Keyboard (shortcut list from the command registry), About (version, licenses and third-party notices).
- Models and providers live under the Models activity item (UI-27 to UI-29), linked from Settings.

**Acceptance criteria**

- [ ] Every setting persists and applies immediately; changes that need a restart say so.
- [ ] Search finds settings by label and description.
- [ ] Screenshots of every category in both layouts and themes.

### UI-27 Models and providers screen

Stage UM (Models, providers and settings) · area `models` · size L · depends on: UI-21, UI-22, UI-25

**Goal.** Let users connect providers, paste API keys, and see and choose the models they can use, including many models through one OpenRouter key.

**Today.** Connections only tests the core and says Ollama is 'Not checked'.

**Scope**

- Models screen with tabs: Providers, Local models (UI-28), CLI agents (UI-29).
- Providers: one row or tile per provider with its mark, name, local or cloud, status (Connected, Not set up, Key rejected, Unreachable) and model count; Set up or Manage.
- Setup sheet: endpoint (prefilled, editable for self-hosted gateways), API key field (masked, write-only; after saving shows 'Saved in Windows Credential Manager, changed <date>' and Replace or Remove, never the key), Test connection with the result, and a note: 'Calls to <company> leave this computer and are billed to your key.'
- OpenRouter explainer in its sheet: one key gives access to models from many providers; usage is billed by OpenRouter.
- Models table for a provider: mark, model, context, tools, vision, input and output price with its source, enabled toggle, search and filters (local, cloud, tools, vision); 'Set price' for unknown prices.

**Acceptance criteria**

- [ ] Add, test, replace and remove a key end to end with a real provider in a manual test, and with recorded responses in automated tests.
- [ ] The renderer never receives a key after it is submitted.
- [ ] Empty, loading, unreachable and key-rejected states; screenshots of each.

### UI-28 Local models screen (Ollama)

Stage UM (Models, providers and settings) · area `models` · size M · depends on: UI-24, UI-27

**Goal.** Make open-source models easy: see what is installed, download more, remove what you don't need.

**Today.** There is no local model view.

**Scope**

- Status of Ollama (running, version, endpoint) with the fix when it is not running ('Start Ollama, then retry').
- Installed models: name, family, size on disk, quantization, last used; Remove.
- Download: a model name field plus a short recommended list (small, medium and large general models and a coding model) maintained in `src/app/renderer/models/recommended.json` with sizes; progress bar, cancel, and an error with a fix.
- Downloaded models appear in every model picker immediately.

**Acceptance criteria**

- [ ] Pull progress and cancel work against a recorded Ollama stream in tests.
- [ ] Screenshots: Ollama not running, installed list, download in progress.

### UI-29 CLI agents screen

Stage UM (Models, providers and settings) · area `models` · size S · depends on: UI-21, UI-25

**Goal.** Show whether Claude Code, Codex and Gemini CLI are ready to use as agents, and how to fix them if not.

**Today.** CLI readiness is only discovered when a run fails.

**Scope**

- One row per CLI with its mark: found or missing, version, signed in or needs sign-in, from `system.checks`.
- Fix actions: 'Install guide' (opens the vendor's official install page in the browser), the exact sign-in command to run with a Copy button, and Recheck.
- Explain that each CLI uses its own account and billing; RoleCrew never sees those credentials.

**Acceptance criteria**

- [ ] Recheck updates the rows without restarting the app.
- [ ] Screenshot with one CLI ready, one missing and one signed out.

### UI-30 Model picker

Stage UM (Models, providers and settings) · area `ui` · size M · depends on: UI-22, UI-25

**Goal.** One consistent control for choosing a model anywhere in the app.

**Today.** Models are typed by hand.

**Scope**

- `ModelPicker` combobox in `src/app/design/`: search, grouped by provider with marks, each option showing context, tools and vision badges, and price (or 'Price unknown').
- Providers that are not set up appear at the bottom with 'Set up' linking to the Models screen.
- Full keyboard support (type to filter, arrows, Enter, Esc) and screen reader announcements.

**Acceptance criteria**

- [ ] Used by New run (UI-31), the crew inspector (UI-16) and the Agents view (UI-12).
- [ ] Handles 500 models (OpenRouter) without lag.
- [ ] Tests for filtering, grouping and keyboard behavior.

### UI-31 New run redesign

Stage UM (Models, providers and settings) · area `workbench` · size M · depends on: UI-23, UI-30

**Goal.** Start a run in a few seconds with any crew and any models.

**Today.** The Welcome tab asks for a typed Ollama model name, a typed workspace path, an 'Analyst debate' button beside a separate Crew dropdown, and a goal.

**Scope**

- Goal-first: a large goal field at the top.
- Crew choice as a row of cards (Single agent, the three templates and saved crews), each showing its members' provider marks and mode.
- Agents section: each crew member with its model from the crew file and a model picker to override it for this run.
- Workspace: recent workspaces plus 'Choose folder' using a narrow preload API that opens the OS folder dialog and returns only the chosen path (record the decision in an ADR; the renderer still never touches the file system).
- Footer: estimated cost range from the selected models, which providers will receive data, and Preview run.

**Acceptance criteria**

- [ ] A run with a cloud lead and a local researcher starts from this screen.
- [ ] No free-text model or path entry is required.
- [ ] Screenshots: empty, filled with a mixed crew, provider not set up.

### UI-32 Thread composer and reconciliation

Stage UM (Models, providers and settings) · area `workbench` · size M · depends on: UI-07

**Goal.** Let the user talk to the crew during a run, and recover clearly after a crash.

**Today.** The thread has no composer; `runs.postMessage` and `runs.reconcile` are in the schema but not implemented.

**Scope**

- Core: implement `runs.postMessage` (event `message.user_posted`, delivered to the recipient's next turn) and `runs.reconcile` (resume, discard changes, stop).
- Composer at the bottom of the Thread: recipient selector (main agent by default, any agent or Everyone), multi-line input, Enter sends, Shift+Enter new line, hint 'Lead reads this before its next step.'
- Reconciliation banner on runs in `needs_reconciliation`: what was in flight, the worktree diff link, and Resume, Discard changes, Stop.

**Protocol change.** Implements runs.postMessage and runs.reconcile.

**Acceptance criteria**

- [ ] A posted message appears in the thread immediately and in the recipient's next packet (visible in the Inspector).
- [ ] Reconcile actions are events and covered by golden tests.

## Stage U1: Workbench frame (2026-12-02 to 2026-12-06)

### UI-05 Command palette and title bar menu

Stage U1 (Workbench frame) · area `workbench` · size M · depends on: UI-02

**Goal.** One keyboard entry point to every run, crew, agent and command.

**Today.** The title bar has text buttons 'Sidebar' and 'Panel'. There is no command palette and no app menu.

**Scope**

- Title bar: app menu (File, Run, View, Help) as a menu button; centered search field 'Search runs, crews and commands' with a Ctrl K hint; layout switch from UI-01.
- `CommandPalette` component (spec section 4): Ctrl+K opens it; groups Runs, Crews, Agents, Commands; fuzzy match; each command shows its shortcut; Enter runs, Esc closes and returns focus.
- Commands registry in `renderer/commands.js` used by menu, palette and shortcuts so each action is defined once.

**Acceptance criteria**

- [ ] Every action in the keyboard table (spec section 7) is in the registry and reachable from the palette.
- [ ] Screen reader announces result count and the selected item.
- [ ] Tests for matching, ordering and focus return.

### UI-06 Grouped runs sidebar with the active crew

Stage U1 (Workbench frame) · area `workbench` · size M · depends on: UI-02, UI-04

**Goal.** Show what needs attention first, and who is in the active run.

**Today.** The sidebar is one flat list of run rows with the goal and state.

**Scope**

- Groups: Needs you, Running, Paused, Done today, Earlier; empty groups hidden; counts in the group header.
- Row: state icon, goal (ellipsis), right-aligned meta (age, or spend when done) in mono.
- Below a separator, the active run's crew: each agent's provider mark, name, model, kind badge and state; the writer marked.
- Context menu (keyboard: Shift+F10): Pause, Stop, Open Inspector, Export transcript.

**Acceptance criteria**

- [ ] Runs move between groups live as events arrive.
- [ ] Empty, loading and core-offline states per spec section 5.2.
- [ ] Matches `mockups/05-workbench` structure; screenshots from the fixture harness attached.

### UI-07 Per-run tabs: Thread, Diff, Ledger, Inspector

Stage U1 (Workbench frame) · area `workbench` · size L · depends on: UI-02

**Goal.** Make each run a workspace with its own views, as designed, instead of overlays and side columns.

**Today.** A run shows the Thread with the Ledger as a side column; the diff opens as an overlay (`DiffReview`); the Run Inspector is only in the bottom panel's Trace tab.

**Scope**

- Opening a run opens its Thread tab. A sub-tab strip under the run title: Thread | Diff | Ledger | Inspector, with counts (for example 'Diff · 2 files').
- Split view: Ctrl+\ shows Thread beside Diff (or Thread beside Ledger); split choice persists per run.
- Editor tabs keep one tab per open run (unchanged); Ctrl+W closes the run tab; Ctrl+Tab cycles sub-tabs.
- Deep links from thread rows: a handoff opens its Inspector span; an approval's 'Show changes' opens the Diff tab at that file.

**Acceptance criteria**

- [ ] All four sub-tabs reachable by mouse and keyboard; state survives switching runs.
- [ ] No overlay remains for the diff; the bottom panel no longer hosts the full Inspector.
- [ ] Screenshots: Thread, Diff, Ledger, Inspector and Thread+Diff split.

### UI-08 Diff tab

Stage U1 (Workbench frame) · area `workbench` · size M · depends on: UI-07

**Goal.** Review proposed and applied changes in a proper editor-style view.

**Today.** `DiffReview.jsx` (67 lines) renders proposals in an overlay.

**Scope**

- File list on the left with added and removed counts and status (proposed, applied, rejected).
- Unified view by default, side-by-side toggle; line numbers; Alt+Down and Alt+Up for next and previous file.
- Header: proposing agent, worktree branch, and 'Changes stay on branch <name>' when the run is done.
- Uses `diff.add` and `diff.del` tokens; monospace; virtualized for large files.

**Acceptance criteria**

- [ ] A 2,000-line diff scrolls smoothly.
- [ ] Keyboard-only review possible end to end.
- [ ] Screenshot with two files, one proposed and one applied.

### UI-09 Ledger tab

Stage U1 (Workbench frame) · area `workbench` · size S · depends on: UI-07

**Goal.** Give the plan, facts and decisions a full view, and keep a compact column as an option.

**Today.** `LedgerPanel.jsx` renders beside the thread only.

**Scope**

- Full-width Ledger tab with sections: Goal, Plan (owner and state per step), Facts, Decisions (agent and time), Spend by agent, Stall count.
- Thread tab gets a 'Show ledger beside thread' toggle (off by default when the window is under 1440px).

**Acceptance criteria**

- [ ] Updates live from events; stall count shows 'n of 3'.
- [ ] Screenshot of the tab and of the thread with the compact column.

### UI-10 Bottom panel: Trace summary, run checks, events, output

Stage U1 (Workbench frame) · area `workbench` · size M · depends on: UI-07, UI-04

**Goal.** Make the panel a quick-glance strip, not a cramped copy of the Inspector.

**Today.** Trace hosts the whole Inspector; Checks shows only core connection; Events shows a count.

**Scope**

- Trace: the last 10 spans with agent, duration, tokens and cost; 'Open in Inspector' opens the Inspector tab at that span.
- Checks: the run checks (single writer per worktree, budget, reviewer ran before accept, stalls, core connection) with pass, warn or fail and the fix.
- Events: virtualized list of the run's events (seq, time, type, actor) with a type filter.
- Output: unchanged (per-agent command output).

**Acceptance criteria**

- [ ] Each tab has empty, loading and error states.
- [ ] Events list handles 10,000 events.
- [ ] Screenshot of each tab with the `bug-fix-waiting` fixture.

### UI-11 Status bar items

Stage U1 (Workbench frame) · area `workbench` · size S · depends on: UI-04

**Goal.** Show the run's essentials at all times.

**Today.** Status bar shows 'Local workspace', run state, core connection and Connections.

**Scope**

- Items in order: worktree branch, run state, 'n agents · 1 writer', budget meter (`spent / limit`, warning at 50%, danger at 90%), per-connection health ('Ollama ✓ Anthropic ✓ Codex ✓'; a failure shows ✕).
- Each item is a button to its detail (branch opens the Diff tab, budget opens the Ledger spend section, health opens Connections).

**Acceptance criteria**

- [ ] Status bar never wraps at 1280px; items collapse from the right with an overflow menu.
- [ ] Screenshot at 1280 and 1920 widths.

### UI-12 Review inbox and Agents views

Stage U1 (Workbench frame) · area `workbench` · size M · depends on: UI-02, UI-04, UI-25

**Goal.** Add the two activity bar destinations the design calls for.

**Today.** Activity bar has Runs, Crews, Connections, Settings.

**Scope**

- Review: pending approvals across all runs (from `approvals.list` without `runId`), newest first, each with run, agent, action, estimated cost and Approve or Open. Count badge on the activity icon.
- Agents: list of agent files (user and repo) with provider mark, model, kind, runtime and where used; open in an editor with validation (reuses `agents.validate`).
- Activity order: Runs, Review, Crews, Agents, Models, Settings (bottom). Models opens the screens from UI-27 to UI-29.

**Acceptance criteria**

- [ ] Approving from Review is identical to approving in the thread (same event, same copy).
- [ ] Badge count updates live; screen reader name includes the count.

### UI-13 Complete the keyboard map

Stage U1 (Workbench frame) · area `workbench` · size S · depends on: UI-05, UI-07

**Goal.** Every shortcut in spec section 7 works and is discoverable.

**Today.** Ctrl+B, Ctrl+J, Ctrl+W, F6 and Enter-to-approve inside the thread exist; the rest do not.

**Scope**

- Add: Ctrl+N new run, Ctrl+Enter approve focused approval, Ctrl+Shift+Backspace reject with note, Ctrl+Shift+W next item waiting for you, Ctrl+. pause or resume, Ctrl+Shift+. stop (with confirm), J and K in the thread, F thread filter, Alt+Up and Alt+Down in Diff.
- Help menu item 'Keyboard shortcuts' lists them from the command registry.

**Acceptance criteria**

- [ ] Shortcuts never fire while typing in an input except Enter, Shift+Enter, Esc and Ctrl+Enter.
- [ ] Tests for each shortcut through the command registry.

## Stage U2: Run Inspector (2026-12-07 to 2026-12-09)

### UI-14 Run Inspector as a full tab

Stage U2 (Run Inspector) · area `inspector` · size L · depends on: UI-07, UI-04

**Goal.** Make the Inspector the place to understand any run step by step.

**Today.** `RunInspector.jsx` lists spans with details and event paging inside the 200px bottom panel; no run stats, no timeline, no run checks.

**Scope**

- Header: run title, run id (mono), state, and six stats: Duration, Turns, Agents, Tokens, Cost, Open approvals.
- Body: span tree (agent turn, model call, handoff, tool call, approval) with indentation, a kind label, a timeline column with bars positioned by start and duration, tokens and cost columns. Selected row highlighted.
- Right pane: selected span details (attributes table with a key column wide enough for `gen_ai.usage.output_tokens`, packet, returned artifact, events).
- Footer: run checks (same source as UI-10).
- Actions: Export transcript, Replay with fake agents (existing `runs.export`).

**Acceptance criteria**

- [ ] Keyboard: arrows move through spans, Right and Left expand and collapse, Enter focuses details.
- [ ] 1,000 spans render and scroll smoothly.
- [ ] Matches `mockups/07-run-inspector` structure; screenshot from the fixture harness.

## Stage U3: Crew canvas (2026-12-10 to 2026-12-13)

### UI-15 Crew canvas layout

Stage U3 (Crew canvas) · area `crew` · size L · depends on: UI-02, UI-25, UI-30

**Goal.** Show the crew as the design does: library, the main agent with its subagents, and an inspector.

**Today.** `CrewSetup.jsx` is a form: agent rows with 'Set main' and 'Add subagent' buttons, crew fields, and member fields.

**Scope**

- Three columns: Agent library (left; saved agents and installed runtimes with provider marks and kind badges; search; 'Import from .claude/agents'), Crew canvas (center), Inspector (right).
- Canvas: the main agent card on top, subagent cards below, connected by labeled edges ('delegates', 'reviews diff', 'huddle'). Cards show the provider mark (UI-25), agent name, model, runtime, write access and budget. Built from positioned elements, not a canvas bitmap, so it stays accessible.
- Add agents by dragging from the library or with the card's 'Add to crew' button (keyboard path required). 'Make main' on any subagent card.
- Header: crew name, mode switch (Delegation | Huddle), 'Saved to <path>', Test with fake agents, Start run.
- Rules strip under the canvas: one writer per worktree, reviewer must run checks, stop conditions.

**Acceptance criteria**

- [ ] YAML stays the source of truth: every canvas action round-trips through the existing YAML document code and `crews.validate`.
- [ ] Full keyboard path: Tab to a library item, Enter adds it, arrow keys move between cards.
- [ ] Matches `mockups/03-crew-setup` structure, restyled to tokens (no colored avatar tiles); screenshot attached.

### UI-16 Crew inspector fields and validation messages

Stage U3 (Crew canvas) · area `crew` · size M · depends on: UI-15, UI-23, UI-30

**Goal.** Let the user configure each agent fully from the crew screen.

**Today.** Member fields are runtime, write access, worktree and instructions. Budget is a crew token budget only.

**Scope**

- Per agent: runtime, model (the model picker from UI-30, any configured provider), write access, worktree, budget per run (USD and tokens), max turns, 'Ask me before' (autonomy override), instructions (monospace).
- Crew: mode, autonomy, crew budget, huddle settings (existing), checks to run before accept.
- Validation messages name the field and the fix ('Two agents can write worktree main. Set Reviewer to Read only.'), shown inline and in a summary.

**Acceptance criteria**

- [ ] All fields saved to YAML and validated by the core; schema updated in `schema/registry/` if needed.
- [ ] Tests for each validation rule's message.

## Stage U4: Native layout (2026-12-14 to 2026-12-17)

### UI-17 Native layout: navigation pane, command bar, runs table, detail pane

Stage U4 (Native layout) · area `native` · size L · depends on: UI-01, UI-02, UI-04

**Goal.** Build the analyst-friendly layout from `mockups/06-native-light` as a full layout, not a restyled Workbench.

**Today.** Choosing the light theme shows a runs table (goal, state, crew, events) beside the run detail, using the Workbench components.

**Scope**

- Navigation pane (labels and icons, 280px, collapsible): Home, Runs, Review (badge), Crews, Agents, Models, Settings.
- Page header ('Runs', 28px) and command bar: New run, Pause all, Filter, Export transcripts; today's spend on the right.
- Runs table: status, run (goal plus status text), crew, step, spend, updated. Sortable; selected row highlighted.
- Detail pane: run title and meta line; message bar for an open approval or error ('Lead wants to write 2 files' with Review changes and Allow); pivot tabs Conversation | Plan | Changes | Trace backed by the same views as the Workbench sub-tabs.
- Analyst runs that finished with a briefing open the Briefing view in the Conversation pivot.

**Acceptance criteria**

- [ ] Same data, events and components as the Workbench; no duplicated business logic.
- [ ] Works in light and dark themes.
- [ ] Screenshots match `mockups/06-native-light` structure at 1280 and 1920 widths.

### UI-18 First-launch layout choice and Home page

Stage U4 (Native layout) · area `native` · size S · depends on: UI-17

**Goal.** Let a new user pick the layout that fits them and land somewhere useful.

**Today.** The app opens on a Welcome tab with the New run form.

**Scope**

- First launch: a one-step chooser 'How do you want to work?' with Workbench (for engineers) and Native (for analysts), each with a screenshot from the fixture set; changeable later.
- Home (Native) and Welcome (Workbench): setup checks summary, recent runs, crew templates, New run.

**Acceptance criteria**

- [ ] Choice stored in layout state; skipping keeps Workbench.
- [ ] Screenshots of the chooser and both home screens.

## Stage U5: Visual QA and release (2026-12-18 to 2026-12-19)

### UI-19 Visual and accessibility QA pass

Stage U5 (Visual QA and release) · area `quality` · size M · depends on: UI-05, UI-06, UI-08, UI-09, UI-10, UI-11, UI-12, UI-13, UI-14, UI-16, UI-18, UI-26, UI-27, UI-28, UI-29, UI-31, UI-32

**Goal.** Close the gap between the build and the design before calling the UI done.

**Today.** No systematic comparison with the mockups or automated accessibility checks.

**Scope**

- Compare every screen from the fixture harness with the mockups and `UI-UX-SPEC.md`; file and fix differences in spacing, hierarchy, copy and states.
- Add axe-core checks to the screenshot test for every screen in both layouts; zero serious or critical violations.
- Check Windows text scaling at 150% and 200% for the main flows.
- Copy pass against spec section 6 (no engine terms, every error names an action).

**Acceptance criteria**

- [ ] A checklist in the PR with each screen, its screenshot and pass or fixed notes.
- [ ] axe results attached; text-scaling screenshots attached.

### UI-20 Release v0.2 with the completed UI

Stage U5 (Visual QA and release) · area `quality` · size S · depends on: UI-19

**Goal.** Ship the completed interface to beta users.

**Today.** v0.1 beta is published.

**Scope**

- Update README screenshots and the offline guide (`docs/guide`) for both layouts.
- Release notes listing the new screens and the layout switch.
- Run the existing beta checklist and signed release workflow.

**Acceptance criteria**

- [ ] Signed v0.2 release published after a clean-machine install.
- [ ] Guide and README show the real v0.2 screens.


## 7. Working rules for these issues

- Read `AGENTS.md`, then the issue, then the spec section and mockup it names. If the mockup and the spec disagree, the spec wins.
- One issue per branch (`codex/ui-NN-short-name`) and per PR, with `Closes #N`.
- Every UI PR attaches screenshots from `npm run test:screens` at 1280x800 and 1920x1080, in each layout the change affects.
- Keep business logic out of layouts: views read the same events and models in both.
- No new third-party UI kits. Use tokens and components from `src/app/design/`; add a component there if a view needs one, and document it in `docs/design/components.md`.
- The review session checks each PR against the issue's acceptance criteria **and** the named mockup and spec sections, and blocks a PR whose screenshots don't match the structure of the mockup.

## 8. Creating the issues

`docs/plan/ui-issues.json` holds the issues above in a form Codex can create on GitHub: one milestone ("v0.2 UI completion", due December 19), labels `ui:foundation`, `ui:design-system`, `ui:settings`, `ui:models`, `ui:workbench`, `ui:inspector`, `ui:crew`, `ui:native`, `ui:quality`, `core:protocol`, plus the existing `size:S/M/L`. After creating them, replace the `UI-NN` keys in each issue's "Depends on" line with the real issue numbers, and add every issue to the RoleCrew AI MVP project board.
