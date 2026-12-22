# UI/UX spec

Status: v0.2 (UI completion), updated November 28, 2026. This spec governs; `docs/plan/UI-COMPLETION-PLAN.md` lists the issues that implement it. The mockups in `docs/design/mockups/` (HTML pages and PNGs) show direction only; where they differ from this document, this document wins.

Chosen direction:
- **Two layouts on one set of views.** **Workbench** (`mockups/05-workbench`) for engineers: dense, keyboard-first, IDE-style. **Native** (`mockups/06-native-light`) for analysts: labeled navigation, command bar, runs table and detail pane. Either layout works in either theme (section 2.1).
- **Crew canvas** (`mockups/03-crew-setup`, restyled to these tokens) is the crew editor in both layouts.
- **Run Inspector** (`mockups/07-run-inspector`) is a sub-tab of every run (Inspector in Workbench, Trace in Native).
- **Briefing** (`mockups/04-briefing-doc`) is how analyst runs present their result; v0.1 shipped it inside the thread.
- Not built: Huddle + Ledger as a standalone frame (`mockups/01-huddle-ledger`; its thread and ledger ideas live inside the Workbench) and Mission Control (`mockups/02-mission-control`).

## 1. Design goals

1. **The agents' conversation is the main object.** The thread is the default tab of every run.
2. **Density with hierarchy.** Show a lot, rank it clearly: 13px base text, 1px separators instead of cards, color reserved for state.
3. **Keyboard first.** Every action has a keyboard path; frequent ones have shortcuts.
4. **State is never ambiguous.** Each agent, run and step shows one of a fixed set of states with icon and text, never color alone.
5. **Cost is visible where it is spent.** Every handoff, turn and approval shows tokens and cost.

What makes a screen look vibecoded, so avoid it: rounded cards around everything, colored avatar tiles on every row, pill chips as decoration, gradients, emoji, oversized padding, more than one accent color, placeholder metrics, and copy that describes the engine instead of the work.

## 2. App frame

```
+--------------------------------------------------------------------------------+
| Title bar 36: app menu (File Run View Help)   [ Search runs, agents  Ctrl K ]   |
+----+------------------+--------------------------------------------------------+
| A  | Sidebar 264      | Run tabs 35: [CSV import drops rows x] [Q3 churn x]      |
| c  | RUNS             +--------------------------------------------------------+
| t  |  Needs you       |                                                        |
| i  |  Running         |  Sub-tabs 32: Thread | Diff · 2 | Ledger | Inspector    |
| v  |  Paused          |  View area (one sub-tab, or a split of two)            |
| i  |  Done today      |                                                        |
| t  | ---------------- |                                                        |
| y  | CREW             +--------------------------------------------------------+
|    |  Lead  waiting   | Panel 200: Trace | Checks | Events | Output            |
| 48 |  ...             |                                                        |
+----+------------------+--------------------------------------------------------+
| Status bar 24: worktree branch | run state | writers | budget | connections     |
+--------------------------------------------------------------------------------+
```

| Region | Size | Behavior |
|---|---|---|
| Title bar | 48px | Logo and name, command search (Ctrl K), Workbench/Native switch. No menu bar: every command is in the palette. Window controls are the OS defaults. |
| Rail | 60px | Icons for Home, Runs, Review (count badge), Crews, Models, Settings (bottom), as on the v0.3 boards. Agents and every section are also Go to commands in the palette. Icon-only buttons have `aria-label`. |
| Sidebar | 264px default, 200 to 400 resizable, collapsible with Ctrl+B | Content depends on the activity item. |
| Run tabs | 35px | One editor-style tab per open run. Active tab has a 1px accent top border. Middle-click or Ctrl+W closes. |
| Sub-tabs | 32px | Thread, Diff, Ledger, Inspector for the active run, with counts ("Diff · 2"). Ctrl+Tab cycles. Split view with Ctrl+\\ shows two side by side. |
| Main area | fill | One tab, or a horizontal split of two (Thread + Diff is the common pair). |
| Panel | 200px default, 120 to 50% resizable, collapsible with Ctrl+J | Quick-glance strip for the active run: Trace (last spans, links into the Inspector), Checks, Events, Output. Never hosts a full view. |
| Status bar | 24px | Read-only summary; items are buttons that jump to detail. |

Minimum window size: 1024 x 640. Below 1280px wide the sidebar collapses to the activity bar and opens as an overlay. Layout sizes persist per profile.

### 2.1 Layout and theme

Layout and theme are two separate settings.

| Setting | Values | Default | Where to change |
|---|---|---|---|
| Layout | Workbench, Native | Chosen on first launch (5.14); Workbench if skipped | Title bar switch (Workbench \| Native), Settings, command palette |
| Theme | Follow system, Dark, Light | Follow system; Native starts in Light the first time it is chosen | Settings, command palette |

Both layouts render the same views (Thread, Diff, Ledger, Inspector, Crew canvas, Review, Agents, Briefing) from the same events. Only the frame differs: Workbench uses the activity bar, runs sidebar, run tabs, panel and status bar; Native uses the frame in section 5.11.

## 3. Tokens

Source of truth: `src/app/design/tokens.json`, exported to `tokens.css` (implemented in PR #67). Values below are the dark theme; the light theme uses the same token names with values in `tokens.json`.

### 3.1 Color

Contrast ratios were computed for these values (WCAG 2.2). Text tokens are at least 4.5:1 on every background they are used on; control borders are at least 3:1.

| Token | Value | Use | Contrast notes |
|---|---|---|---|
| `bg.app` | `#141518` | Window background, activity bar, sidebar | |
| `bg.surface` | `#1A1C20` | Main area, panel | |
| `bg.raised` | `#202328` | Menus, popovers, input fields, approval row | |
| `bg.selected` | `#1E2A3D` | Selected row, active tab background | |
| `bg.hover` | `#23262C` | Row and button hover | |
| `border.subtle` | `#2C3037` | Region separators (decorative, 1px) | 1.3:1, not used for controls |
| `border.control` | `#6B7380` | Input, select and checkbox borders | 3.6:1 on surface |
| `text.primary` | `#E8EAED` | Body text, titles | 14.2:1 on surface |
| `text.secondary` | `#A9AFB8` | Metadata, labels | 7.7:1 on surface |
| `text.muted` | `#8B929C` | Timestamps, hints | 5.4:1 on surface, 4.6:1 on selected |
| `accent` | `#5B9BFF` | Focus rings, links, active indicators, Working state | 6.2:1 on surface |
| `accent.solid` | `#2F6FE0` | Primary button fill | White text 4.7:1 |
| `state.waiting` | `#E8B04B` | Waiting for you | 8.7:1 |
| `state.success` | `#62C98E` | Done, checks passed | 8.3:1 |
| `state.danger` | `#F2827B` | Failed, blocked, destructive | 6.7:1 |
| `state.idle` | `#8B929C` | Idle | same as muted |
| `diff.add.bg` / `diff.add.text` | `#183324` / `#9FE0B4` | Added lines | 9.0:1 |
| `diff.del.bg` / `diff.del.text` | `#3A1A1A` / `#F4B1AC` | Removed lines | 8.7:1 |

Rules: one accent color. State colors are never the only signal; each state also has an icon and a word. No gradients, no shadows except the popover elevation below.

### 3.2 Typography

| Token | Font | Size / line height | Weight | Use |
|---|---|---|---|---|
| `type.title` | Inter | 15 / 20 | 600 | Screen and panel titles |
| `type.body` | Inter | 13 / 20 | 400 | Default text, thread messages |
| `type.body.strong` | Inter | 13 / 20 | 600 | Agent names, emphasis |
| `type.label` | Inter | 12 / 16 | 500 | Field labels, metadata |
| `type.caps` | Inter | 11 / 16 | 600, +0.06em, uppercase | Section headers in sidebar and panels only |
| `type.mono` | JetBrains Mono | 12 / 20 | 400 | Code, diffs, paths, IDs, numbers in tables |

Fonts ship with the app (both under the SIL Open Font License); fallbacks are Segoe UI and Consolas. All numbers in tables and meters use tabular figures.

### 3.3 Spacing, size, radius, elevation, motion

- Spacing scale (4px base): 2, 4, 8, 12, 16, 20, 24, 32.
- Row heights: tree row 26, log row min 28, table row 32, button 28 (small 24), input 28.
- Radius: 2 for buttons and inputs, 4 for popovers and the approval row, 0 for regions. No pill shapes except the count badge.
- Elevation: only menus, popovers and dialogs float: `0 8px 24px rgba(0,0,0,0.45)` plus a `border.subtle` outline.
- Motion: 120ms ease-out for hover and expand; streaming text has no animation. Respect `prefers-reduced-motion` by removing all non-essential transitions.

### 3.4 Icons

Lucide (ISC license, recorded in `src/app/design/ICONS.md`) through the `Icon` component, at 16px (UI) and 20px (activity and navigation), stroke 1.5. No inline ad hoc SVGs in screens, no emoji.

## 4. Components

Built once in `src/app/design/components/`, documented in `docs/design/components.md` (#12). Every component has hover, focus-visible (2px `accent` ring, 2px offset), disabled and busy states where they apply.

| Component | Anatomy and rules |
|---|---|
| `Button` | Variants: primary (`accent.solid`), secondary (`bg.raised` + `border.control`), ghost (text only), danger (text `state.danger`, confirm required). Label is a verb ("Approve", "Stop run"). Busy state shows a 12px spinner and keeps width. |
| `IconButton` | 28x28, requires `aria-label` and a tooltip with the shortcut. |
| `Input`, `Select`, `TextArea` | `bg.raised`, `border.control`, 28px high. Label above (`type.label`). Error text below in `state.danger` with an icon, naming the fix. |
| `Tabs` | Editor tabs (35px) and panel tabs (32px, caps). Arrow keys move between tabs; Enter activates. |
| `TreeRow` | 26px. Indent 12px per level. Status dot, label (ellipsis), right-aligned meta in `type.mono` muted. |
| `StatusIndicator` | Icon + word for each state in section 6.1. Never a dot alone except in dense tree rows, where the row's accessible name includes the state word. |
| `Kbd` | Shortcut hint, `type.mono` 11px, 1px `border.control`, radius 2. |
| `LogRow` | Thread row: time (mono, muted, 52px), actor (strong, 120px, agent kind badge on hover), content. Supports collapsed child rows (tool calls). |
| `HandoffRow` | LogRow variant: "Lead → Researcher", task text, linked plan step, tokens and cost. Expand shows the packet. |
| `ApprovalRow` | Inline in the thread. 3px left border `state.waiting`, `bg.raised`. Title "<Agent> wants to <action>", detail line (worktree, files, +/- lines, estimated cost, tokens), rule line ("Asked because: first write in this run"), actions: Approve (Ctrl+Enter), Show packet, Edit instruction, Reject with note, Always allow for this crew. |
| `DiffView` | Unified by default, side by side toggle. Line numbers, file list with +/- counts, keyboard next/previous file (Alt+Down/Up). |
| `Meter` | Budget usage: label, bar, `spent / limit` in mono. Turns `state.waiting` at 50%, `state.danger` at 90%. |
| `Table` | 32px rows, sticky header, sortable columns marked with an icon, numbers right-aligned. |
| `MessageBar` | For run-level notices (core restarted, provider unreachable). Icon, one-line message, one action. |
| `ProviderMark` | The provider's official mark at 16, 20 or 24px, used as its brand guidelines allow with the source recorded in `src/app/brand/providers/NOTICE.md`; otherwise a neutral two-letter monogram. Always paired with the provider or model name; never recolored. |
| `ModelPicker` | Searchable combobox grouped by provider (with marks); each option shows context, tools and vision badges and price or "Price unknown". Providers not set up are listed last with "Set up". Used everywhere a model is chosen. |
| `SettingRow` | Label and one-line description on the left, control on the right, 1px separator below. Settings and Models screens are built from these rows under section headings, not cards. |
| `CommandPalette` | Ctrl+K. Searches runs, crews, agents and commands. Results grouped, each showing its shortcut. |
| `StatusBar` | Items: worktree branch, run state, writer count, budget, connection health. Each is a button to its detail. |

## 5. Screens

Each screen lists purpose, content, states and actions. Empty, loading and error states are required for every screen.

### 5.1 First launch and setup
- Purpose: get from install to a working connection and workspace.
- Content: a checklist page with rows for Ollama, Claude Code, Codex, Git and a cloud key. Each row shows Found, Missing or Needs sign-in, with one action (Install guide, Open sign-in, Add key).
- Rules: never blocks the app; the user can skip to an empty Runs view. Keys are entered in a dialog that writes to Windows Credential Manager through the core; the field never re-displays a saved key, only "Saved on this computer, last changed <date>".

### 5.2 Runs sidebar
- Groups: Needs you, Running, Paused, Done today, Earlier. Each row: state, run title (from the goal), right meta (age or cost).
- Below a separator: the active run's crew with each agent's name, runtime and state.
- Actions: New run (Ctrl+N), right-click menu: Pause, Stop, Open Inspector, Export transcript.
- Empty: "No runs yet. Start one from a crew template." with a New run button.

### 5.3 Thread tab
- Header strip (30px): mode, autonomy level, filter (F), "Jump to waiting" when an approval is open.
- Rows in order: goal, plan posted, messages, handoffs, tool calls (collapsed: "3 tool calls · read_file ×3"), decisions, approvals, results.
- Filters: Everything, Needs you, Handoffs, Decisions, Tool calls.
- Composer at the bottom: recipient selector (defaults to main agent; can pick any agent or Everyone), single-line input that grows to 6 lines, Enter sends, Shift+Enter new line. Hint line: "<Agent> reads this before its next step."
- Streaming: text appears as it arrives; the row shows "Thinking" or "Working" until done. Auto-scroll only when the user is at the bottom; otherwise show "New activity ↓".
- Performance: virtualized; 10,000 rows scroll at 60fps; opening a run shows the last 200 rows within 300ms.

### 5.4 Approval
- Appears as `ApprovalRow` in the thread, a count on the Review activity item, and "Waiting for you" in the run state.
- "Show packet" opens a side sheet with the exact text and file list that will be sent or the exact command and working directory that will run.
- "Reject with note" requires text; the note is delivered to the agent as an instruction.
- "Always allow for this crew" writes a rule to the crew file after a confirm that names the rule ("Allow Lead to write files in its worktree without asking").

### 5.5 Diff sub-tab
- A sub-tab of the run, never an overlay. Opens from a handoff, an approval ("Show changes") or the result, scrolled to the relevant file.
- Left: file list with added and removed counts and status (proposed, applied, rejected). Right: unified diff by default, side-by-side toggle, line numbers. Alt+Down and Alt+Up move between files.
- Shows which agent proposed it and whether it is applied, pending approval or rejected.
- **Keep changes** appears when a run stops early or fails with at least one applied change. The result keeps the original stop reason. Pending and rejected edits stay out.
- In a plain folder, approved edits stay in a private copy until **Keep changes** or **Accept result** copies them back. The result names the folder, backups and any files skipped because they changed.
- In a Git repository, changes stay on the writer’s branch. **Copy merge command** copies a command for the owner to run. RoleCrew never merges or pushes.

### 5.6 Ledger sub-tab (and compact column)
- Sections: Goal, Plan (checklist with owner and state per step), Facts, Decisions (each with agent and time), Spend by agent, Stall count ("0 of 3").
- Read only; the user influences it through the composer.
- The Thread sub-tab can show a compact ledger column beside the thread (toggle; off by default under 1440px wide).

### 5.7 Crew canvas
- Left: agent library (installed runtimes and saved agents) with kind badge (`model` or `cli`).
- Center: the crew: main agent on top, subagents below, labeled edges ("delegates", "reviews diff"). Drag from the library or use a card's "Add to crew" button (keyboard path required). Cards are positioned elements, not a bitmap canvas, so they stay focusable and readable by screen readers. The YAML file remains the source of truth; every canvas action round-trips through it.
- Right inspector for the selected agent: runtime, model, write access (Own worktree or Read only), budget per run, max turns, "Ask me before" (autonomy), instructions (monospace).
- Header: crew name, mode switch (Delegation | Huddle), the file path the crew is saved to, Test with fake agents, Start run.
- Rules strip under the canvas: one writer per worktree, reviewer must run checks before approving, stop conditions (rounds, budget, stalls).
- Validation messages name the fix ("Two agents can write worktree A. Set Reviewer to Read only.").

### 5.8 Run Inspector sub-tab
- Header: run title, ID (mono), state, and six stats: Duration, Turns, Agents, Tokens, Cost, Open approvals.
- Body: span list as a tree (agent, model call, handoff, tool, approval) with a timeline column (bars positioned by start and duration), tokens and cost. Arrow keys move, Right and Left expand and collapse, Enter focuses details.
- Right: selected span details: attributes (key column wide enough for `gen_ai.usage.output_tokens`), packet sent, artifact returned, events.
- Footer: run checks ("Single writer per worktree: pass", "Reviewer has not run: required before accept").
- Actions: Export transcript (Markdown, JSON), Replay with fake agents.

### 5.9 Models (providers, local models, CLI agents)
Opened from the Models activity item (Workbench) or navigation entry (Native). Three tabs.
- **Providers:** one row per provider with its mark, name, local or cloud, status (Connected, Not set up, Key rejected, Unreachable) and model count; Set up or Manage. The setup sheet has the endpoint (prefilled), a write-only API key field (after saving: "Saved in Windows Credential Manager, changed <date>" with Replace and Remove; the key is never shown again), Test connection with its result, and "Calls to <company> leave this computer and are billed to your key." OpenRouter's sheet explains that one key reaches models from many providers, billed by OpenRouter. Selecting a provider shows its models table: mark, model, context, tools, vision, input and output price with source, enabled toggle, search and filters, and "Set price" for unknown prices.
- **Local models:** Ollama status with the fix when it is not running; installed models (name, family, size, quantization, last used, Remove); download by name or from a short recommended list, with progress and Cancel.
- **CLI agents:** Claude Code, Codex and Gemini CLI with mark, found or missing, version, signed in or needs sign-in, and fixes (Install guide, the sign-in command with Copy, Recheck). Each CLI uses its own account; RoleCrew never sees those credentials.

### 5.9.1 Settings
- Left: categories (General, Appearance, Runs and approvals, Privacy and data, Updates, Keyboard, About) and a search box that filters across them. Right: `SettingRow`s under section headings.
- Appearance shows layout (Workbench, Native) and theme (Follow system, Dark, Light) as choices with preview thumbnails, plus density and Reset layout.
- Runs and approvals: default autonomy, default run and crew budgets, ask before the first cloud call.
- Privacy and data: what stays on this computer, diagnostics (off by default), export or delete run history.
- Settings apply immediately; anything that needs a restart says so.

### 5.9.2 New run
- Goal field first and largest. Crew choice as cards (Single agent, templates, saved crews) with each member's provider mark and the mode. Agents list with each member's model and a `ModelPicker` to override it for this run. Workspace from recent folders or "Choose folder" (OS dialog through a narrow preload call that returns only the path). Footer: estimated cost range, which providers will receive data, Preview run.
- No step requires typing a model name or a folder path.

### 5.10 Status bar
`⎇ <branch>` · run state · "3 agents · 1 writer" · budget `$0.84 / $5.00` · connection health ("Ollama ✓ Anthropic ✓ Codex ✓", a failed one shows ✕ and opens Models). Items collapse from the right into an overflow menu below 1280px; the bar never wraps.

### 5.11 Native layout
Reference: `mockups/06-native-light`.
- **Navigation pane** (280px, labels and icons, collapsible to icons): Home, Runs, Review (count badge), Crews, Agents, Models, Settings. Selected item: `bg.selected` with a 3px accent bar on the left.
- **Page header**: page title at 28px and a command bar under it. Runs page commands: New run, Pause all, Filter, Export transcripts; today's spend right-aligned.
- **Runs table**: status icon, Run (goal with status text below), Crew, Step ("3 of 5", "Round 4"), Spend, Updated. Sortable columns, 40px rows, selected row highlighted.
- **Detail pane** (beside the table, 40% width, resizable): run title, meta line (crew, mode, started by), a message bar for an open approval or error with its actions (for example Review changes, Allow), then pivot tabs Conversation | Plan | Changes | Trace. These render the same Thread, Ledger, Diff and Inspector views as the Workbench sub-tabs.
- Analyst runs that end in a briefing show the Briefing view first in Conversation.

### 5.12 Review inbox
- All pending approvals across runs, newest first. Row: run, agent, action ("wants to write 2 files"), estimated cost, age; actions Approve, Reject with note, Open in run.
- Approving here records the same event as approving in the thread. The activity and navigation badge shows the count.

### 5.13 Agents
- List of agent files from the user and repo folders: name, kind badge, runtime, model, where used (crews). Selecting one opens its settings and instructions with validation messages that name the fix.

### 5.14 First launch: choose a layout
- One screen before setup: "How do you want to work?" with two choices, each with a screenshot: Workbench ("For engineers: runs, diffs and traces side by side") and Native ("For analysts: a runs table with details and briefings"). "Skip" keeps Workbench. Changeable any time from the title bar.

## 6. Copy

### 6.1 States
| State | When | Icon + color |
|---|---|---|
| Idle | Agent has no work assigned | hollow circle, `state.idle` |
| Thinking | Waiting for a model's first token | spinner, `accent` |
| Working | Streaming output or running a tool | filled circle, `accent` |
| Waiting for you | An approval or question is open | triangle, `state.waiting` |
| Blocked | Cannot continue without a fix (missing key, CLI signed out, budget reached) | square, `state.danger` |
| Done | Finished its part | check, `state.success` |
| Failed | Ended with an error | cross, `state.danger` |

Run-level states shown to the user: Planned, Running, Waiting for you, Paused, Done, Failed, Stopped.

### 6.2 Patterns
- Approval title: "<Agent> wants to <verb> <object>". Examples: "Lead wants to write 2 files", "Reviewer wants to run `dotnet test`".
- Asked-because line: "Asked because: <rule>". Rules: first write in this run, shell command, starting a new agent, budget past 50%, crew set to approve every step.
- Errors: what happened, then the action. "Anthropic rejected the key. Open Models to replace it." Never "Error 401" alone.
- Cost: always "$0.31 est." before a call and "$0.29" after. Unknown price: "Price unknown", never "$0.00".
- Local models: "Runs on this computer. Nothing is sent." Cloud: "Sent to <company>. Billed to your key."
- Empty states say what the area is for and the one action to fill it.

### 6.3 Vocabulary
Use the terms in `docs/product/PRODUCT-SPEC.md` section 4. Never show: "role not recorded", "attempt", "lease", "projection", "packet" (say "what will be sent", except in the Inspector), raw exception text.

## 7. Keyboard

| Action | Shortcut |
|---|---|
| Command palette | Ctrl+K |
| New run | Ctrl+N |
| Toggle sidebar / panel | Ctrl+B / Ctrl+J |
| Approve focused approval | Ctrl+Enter |
| Reject with note | Ctrl+Shift+Backspace |
| Jump to next item waiting for you | Ctrl+Shift+W |
| Pause / resume run | Ctrl+. |
| Stop run | Ctrl+Shift+. (confirm) |
| Move through thread rows | J / K, Enter expands |
| Filter thread | F |
| Next / previous diff file | Alt+Down / Alt+Up |

No shortcut fires while typing in the composer except Enter, Shift+Enter, Esc and Ctrl+Enter.

## 8. Accessibility

- WCAG 2.2 AA contrast as in section 3.1.
- Full keyboard operation; visible focus everywhere; logical tab order: activity bar, sidebar, tabs, main, panel, status bar. F6 cycles regions.
- Screen readers: regions are landmarks with names; the thread is a `log` region with `aria-live="polite"`, announcing at most one summary per 2 seconds during streaming ("Lead is writing"), and announcing approvals immediately ("Lead wants to write 2 files. Approval needed.").
- Never color alone for state. Targets at least 24x24px.
- Respects Windows text scaling up to 200% without clipping in the main flows.

## 9. Acceptance for UI PRs

A UI PR is reviewed against: tokens only (no raw hex or px outside the scale), components from `src/app/design/`, all four states (empty, loading, error, filled) for screens, keyboard path, screen reader name for every control, copy from section 6, and screenshots from the fixture harness (`npm run test:screens`) at 1280x800 and 1920x1080 in each affected layout, with a note on how the screen matches the named mockup. The review session blocks a UI PR whose screens do not match the mockup's structure.
