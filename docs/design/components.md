# Workbench component contract

This contract covers the reusable controls in `src/app/design/components/`. The approved Workbench UI/UX spec governs structure and behavior; `src/app/design/tokens.json` supplies both dark and light theme values; the Workbench copy guide supplies user-facing wording. The examples below illustrate content, not seed data for production.

## Shared rules

- Use token **keys** for theme colors, type, spacing, control sizing, radii, borders, focus, elevation and motion. Where a component below specifies an exact dimension that has no shared token (for example the 35px editor tab or 52px time column), that dimension is its layout contract in both themes. The same component must work with the `dark` and `light` entries of `tokens.json`; never infer state from a color value. `border.subtle` separates regions but is not a control boundary; use `border.control` on interactive fields and outlined controls.
- Interactive targets are at least `size.target-min` in both axes. Use the four typography properties (`.font-family`, `.size`, `.line-height`, `.weight`) under `type.body` for default text, `type.label` for labels, and `type.mono` for paths, code, times, counts and currency; numeric text also uses `type.numeric.variant`. The `type.caps` properties are reserved for section headers and panel tabs. These names denote token families; the full property names are the JSON keys, for example `type.body.size` and `type.caps.letter-spacing`.
- An enabled control has a visible hover treatment using `bg.hover` or a documented variant token. `:focus-visible` uses a `focus.width` solid `accent` ring at `focus.offset`. Disabled controls cannot be activated or reached by Tab, expose native `disabled` or `aria-disabled`, and keep their label readable. A busy action retains its label and width, exposes `aria-busy="true"`, prevents duplicate activation, and announces the eventual result. Static elements have no invented hover, disabled or busy appearance.
- Use `motion.duration` and `motion.easing` for hover and expansion; use `motion.reduced-duration` when reduced motion is requested. Streaming text never animates. Icons come through the shared `Icon` component at `size.icon` (or `size.activity-icon` in the activity bar) with `icon.stroke`. State always has a word and an icon in normal layouts; a compact tree may show a dot only when its accessible name contains the state word.
- Keyboard focus order follows activity bar → sidebar → tabs → main → panel → status bar. F6 cycles these named regions. Shortcuts do not fire while typing in the Thread composer except Enter, Shift+Enter, Esc and Ctrl+Enter. Each control below must have an accessible name; icon-only controls need an explicit `aria-label`. At 200% Windows text scaling, labels may wrap and rows grow rather than clip or hide an action.
- Agent states are **Idle**, **Thinking**, **Working**, **Waiting for you**, **Blocked**, **Done**, **Failed**. Run states are **Planned**, **Running**, **Waiting for you**, **Paused**, **Done**, **Failed**, **Stopped**. Read the recorded state: elapsed time does not determine it. An agent may be Done while its run is Running.

## Controls

### 1. Button

| Contract | Requirement |
|---|---|
| Anatomy and size | Text verb label, optional leading `Icon`, optional busy spinner. Height `size.button`, compact `size.button-small`; horizontal padding `space.12`; `radius.control`. An icon-only `IconButton` is `size.button` square and needs an `aria-label` plus a shortcut tooltip when a shortcut exists. |
| Variants | Primary: `accent.solid` with `text.on-accent`, hover `accent.solid-hover`, pressed `accent.solid-active`. Secondary: `bg.raised`, `border.control`, `text.primary`; ghost: text with hover `bg.hover`; danger: `state.danger` text and a confirmation before a destructive action. Do not use danger color as a general accent. |
| States | Hover and press follow the variant; focus uses the shared ring. Disabled retains a discernible verb and cannot submit. Busy shows a `space.12` spinner, keeps the original button width and verb, and blocks another click. |
| Keyboard and check | Tab focuses, Space or Enter activates. A focused **Stop run** opens a confirmation on activation; cancelling it does not stop the run. A busy **Approve** cannot dispatch twice. |

### 2. Input

| Contract | Requirement |
|---|---|
| Anatomy and size | Label above the field in `type.label`; `bg.raised`, `border.control`, `text.primary`, `radius.control`, height `size.input`. Use `space.8` interior padding. `TextArea` shares the field styling and grows with content; the Thread composer grows to six lines. |
| States | Hover keeps a visible `border.control`; focus adds the shared ring. Invalid input has an error icon and `state.danger` fix text below, linked through `aria-describedby`, without relying on color. Disabled is named and noneditable. A pending validation or save exposes busy status without replacing entered text. |
| Keyboard and check | Tab reaches the input; typing edits; Esc abandons an open edit where the flow provides cancel. In the composer Enter sends, Shift+Enter inserts a newline, and an empty message cannot send. An invalid connection field says what to fix, such as “Enter an endpoint URL.” |

### 3. Select

| Contract | Requirement |
|---|---|
| Anatomy and size | Label above; closed trigger height `size.input`, `bg.raised`, `border.control`, `radius.control`, visible chosen value and chevron. The popup uses `bg.raised`, `radius.popover`, `elevation.popover`; options meet `size.target-min`. |
| States | Trigger and options show `bg.hover` on pointer hover and the shared focus ring from keyboard. Disabled cannot open. If options are loading, announce loading and prevent selection until populated; errors name a recovery action. A missing choice is explicit text, not an empty blank. |
| Keyboard and check | Tab reaches the trigger; Enter or Space opens; Up/Down moves the active option; Enter commits; Esc closes without changing the value. In the Thread recipient selector, choosing **Everyone** updates the visible selection and the composer hint. |

### 4. Tabs

| Contract | Requirement |
|---|---|
| Anatomy and size | Editor tabs are 35px high with a 1px `accent` top border on the active tab and `bg.selected`; panel tabs are 32px high in `type.caps`. Each tab has a named `tab` role and an associated `tabpanel`. Editor tabs have a close target of at least `size.target-min` where closable. |
| States | Hover uses `bg.hover`; keyboard focus gets the shared ring; active tab has both border and `aria-selected="true"`. A disabled tab is announced unavailable and skipped. Loading content belongs in the panel, not a blank tab label. |
| Keyboard and check | Tab enters the tab list once; Left/Right moves focus; Enter activates the focused tab. Ctrl+W closes the active closable editor tab; middle-click also closes it. Focus moves to the adjacent tab and its panel after close. |

### 5. Table

| Contract | Requirement |
|---|---|
| Anatomy and size | Semantic table with sticky header, rows `size.table-row`, `border.subtle` row separators, `type.body` text. Numeric columns use `type.mono`, `type.numeric.variant`, and right alignment. A sortable header has a sort icon and `aria-sort`. |
| States | Hover highlights the row with `bg.hover`; selected actionable row uses `bg.selected` and exposes selection in text or ARIA. Disabled row actions are unavailable, without suppressing row data. Loading, error and empty table content each state the table purpose and next action. |
| Keyboard and check | Tab reaches sort headers and row actions; Enter or Space on a header toggles ascending then descending and updates `aria-sort`. Sorting **Cost** must compare numeric amounts, not formatted currency strings; unknown prices sort after known prices and display “Price unknown.” |

### 6. Tree row

| Contract | Requirement |
|---|---|
| Anatomy and size | Height `size.tree-row`, depth inset `space.12` per level, status cue, ellipsized label, right-aligned muted `type.mono` metadata. Expand affordance comes before the label. Use `bg.selected` for the current row, `border.subtle` only for structural separation. |
| States | Hover uses `bg.hover`; focus uses the shared ring; selected and expanded are separately exposed (`aria-selected`, `aria-expanded`). A row with unavailable action remains readable and does not expand. Loading children are announced under the parent. |
| Keyboard and check | Up/Down moves between visible rows; Right expands or enters children; Left collapses or returns to parent; Enter opens the row’s detail. Expanding a run span reveals its child tool calls without moving focus unexpectedly. The row accessible name includes “Working” even if only a compact dot is visible. |

### 7. Status dot / indicator

| Contract | Requirement |
|---|---|
| Anatomy and size | The compact dot is one `size.icon` slot inside a tree row. Elsewhere render `StatusIndicator` as an `Icon` plus the state word in `type.label`. Idle uses a hollow circle and `state.idle`; Thinking a spinner and `accent`; Working a filled circle and `accent`; Waiting for you a triangle and `state.waiting`; Blocked a square and `state.danger`; Done a check and `state.success`; Failed a cross and `state.danger`. |
| States | This is a read-only state cue, so hover, disabled and busy control behavior do not apply. The Thinking spinner indicates recorded state, not a decorative loading animation; reduced motion still has the word “Thinking.” State changes replace icon, word and accessible name together. |
| Keyboard and check | The indicator itself is not a Tab stop. In a dense tree, screen reader focus on “Reviewer, Working, running `dotnet test`” must include the state word. A Done agent inside a Running run keeps those two distinct labels. |

### 8. Keyboard hint

| Contract | Requirement |
|---|---|
| Anatomy and size | `Kbd` presents a shortcut in `type.mono` at 11px, 1px `border.control`, `radius.control`, and `space.4` horizontal padding. Show actual platform keys, for example “Ctrl+Enter”. The hint is paired with its action label. |
| States | A hint is explanatory text, not a button: no hover, focus, disabled or busy control treatment. When its action is unavailable, the parent control explains why; the hint must not imply a working shortcut. |
| Keyboard and check | The hint has no Tab stop and never captures a key. On a focused approval, Ctrl+Enter activates Approve; when focus is in the composer, Ctrl+Enter follows the composer exception and does not approve an unrelated row. |

### 9. Message bar

| Contract | Requirement |
|---|---|
| Anatomy and size | Inline run-level notice on `bg.raised` with `border.subtle`, icon, one-line message and one action button. Minimum height `size.table-row`, `space.8` padding; text may wrap under scaling. Error text names the failure and a usable next step. |
| States | The message bar itself is static. Its action uses Button hover, focus, disabled and busy behavior. For a retry countdown, announce time only when a retry is scheduled; do not invent progress. Changes to a critical notice are announced once, not on every timer tick. |
| Keyboard and check | Tab reaches the action. “RoleCrew couldn’t reach Ollama. Start Ollama, then test the connection.” with **Test connection** opens the connection test; a failed test leaves the message and a recovery action visible. |

### 10. Approval row

| Contract | Requirement |
|---|---|
| Anatomy and size | Inline Thread row with `bg.raised`, `radius.popover`, a 3px `state.waiting` left border, title “{Agent} wants to {verb} {object}”, scope, cost/tokens, “Asked because: {matched rule}”, and actions. Show worktree or destination and affected paths or the exact command. Before a paid call use “$0.31 est.”; after settlement use the actual cost; unknown price says “Price unknown.” |
| States | Pending row exposes **Approve**, **Show what will be sent**, **Edit instruction**, **Reject with note** and, only when a savable rule exists, **Always allow for this crew**. Focus and hover belong to the action buttons. Busy approval blocks a second dispatch and keeps the row visible until a recorded decision. Resolved rows show the decision and owner note where present; do not claim a write occurred until confirmed. |
| Keyboard and check | J/K moves between Thread rows; Enter expands the focused row; Ctrl+Enter approves the focused pending approval; Ctrl+Shift+Backspace opens **Reject with note**, whose note is required. **Show what will be sent** opens a side sheet with the exact dispatch preview. **Always allow** confirms the named agent, action and scope before saving a crew rule. When an approval opens, announce its title and “Approval needed” immediately, once. |

### 11. Log row

| Contract | Requirement |
|---|---|
| Anatomy and size | Thread row minimum `size.log-row`, time column 52px in muted `type.mono`, actor column 120px in `type.body-strong`, then content. A child group of tool calls is collapsed with a real count and summary. A Handoff variant names source and destination, task, linked plan step, tokens and cost; expansion shows what was sent. |
| States | Hover uses `bg.hover`; focus uses the shared ring; expanded state is announced. Thinking or Working comes from recorded agent state; streaming text appears without animation. Child loading and errors are shown in the expanded row with a recovery action where available. |
| Keyboard and check | J/K moves between visible Thread rows; Enter toggles child expansion. Expanding “3 tool calls · read_file ×3” shows three actual calls. When the viewer is at the bottom, new rows auto-scroll; otherwise preserve position and show **New activity ↓**. The Thread `log` landmark uses polite live announcements at most once per two seconds during streaming. |

### 12. Diff view

| Contract | Requirement |
|---|---|
| Anatomy and size | Unified diff by default; side-by-side toggle. File list shows actual paths and +/- counts. Code and line numbers use `type.mono`; additions use `diff.add.bg` and `diff.add.text`, removals use `diff.del.bg` and `diff.del.text`, plus textual “added” or “removed” in accessible line labels. Header names proposing agent and applied, pending approval or rejected state. |
| States | File rows and toggle use shared hover and focus behavior; unavailable file or mode actions are disabled with a reason. Loading states name the file being loaded; error states offer retry. An empty diff states that the selected result contains no file changes. |
| Keyboard and check | Tab reaches file list and view toggle; Alt+Down/Alt+Up moves to next/previous file and announces path and count. Switching modes keeps the selected file and approximate line position. A result notice says “Changes stay on branch {name}” and never suggests that accepting a result merges or pushes it. |

### 13. Panel

| Contract | Requirement |
|---|---|
| Anatomy and size | Named landmark below the main editor, default height 200px; resize from 120px to half the window; `bg.surface`, `border.subtle` separator, `radius.region`. Contains 32px panel tabs **Trace**, **Checks**, **Events** and one active panel body. Persist size per profile. |
| States | Resize handle and collapse button have hover and visible focus; a collapsed panel is removed from Tab order while its state remains exposed on the toggle. Each tab body has meaningful empty, loading, error and filled content; a stalled check names the fix. |
| Keyboard and check | Ctrl+J collapses or restores; F6 enters the panel when open; arrow keys and Enter operate its tabs. Keyboard users can adjust the focused resize handle with Up/Down, clamped to the same bounds, and the new height is announced. At 1024×640, panel content scrolls rather than clipping its controls. |

### 14. Status bar

| Contract | Requirement |
|---|---|
| Anatomy and size | 24px high region with separate buttons for worktree branch, run state, writer count, budget and connection health. `bg.app`, `border.subtle` top divider, `type.label`; branch and budget values use `type.mono` and tabular figures. At scaling, allow horizontal overflow or a detail menu instead of clipping names. |
| States | Each button has `bg.hover` and the shared focus ring. Missing or unavailable detail is disabled with a readable reason. Connection failure uses the health icon and a word, not color alone. Budget shows spent / limit; at 50% use `state.waiting`, at 90% `state.danger`, with a textual percentage. |
| Keyboard and check | F6 reaches the status bar; Tab moves item to item; Enter opens that item’s detail. Activating failed **Ollama · Needs attention** opens Connections. Activating budget opens the run’s spend detail, preserving the exact settled amount. |

### 15. Tooltip

| Contract | Requirement |
|---|---|
| Anatomy and size | Short, noninteractive description for an icon-only action or shortcut. Use `bg.raised`, `text.primary`, `type.label`, `radius.popover`, `border.subtle`, `elevation.popover`, `space.8` padding. Include a `Kbd` hint when there is a shortcut. It must not be the only source of the button’s accessible name. |
| States | Appears on pointer hover and keyboard focus after the same short delay; remains visible while either the trigger or tooltip is hovered, or while the trigger retains keyboard focus. Esc dismisses it without moving focus. It closes once both hover and focus have left. It does not receive focus, cover the trigger, or appear for a disabled native button without a focusable wrapper that explains the reason. No busy state belongs to the tooltip. |
| Keyboard and check | Focusing the sidebar toggle reveals “Toggle sidebar” and “Ctrl+B”; pressing Esc dismisses the tooltip without toggling the sidebar. A screen reader gets the button’s `aria-label` without depending on tooltip visibility. |

### 16. Command palette and menu bar

| Contract | Requirement |
|---|---|
| Anatomy and size | `renderer/frame/CommandPalette.jsx`: a modal dialog with a search combobox and a grouped listbox (Runs, Crews, Agents, Commands). Options are `size.table-row` high; each command shows its shortcut in a `Kbd`. `bg.raised`, `border.control`, `radius.popover`, `elevation.popover`. The title bar menu bar (File, Run, View, Help) and the search button that opens the palette sit in `frame/TitleBar.jsx`. Both read `renderer/commands.js`; a menu entry, a palette result and a shortcut for the same action are one registry entry. |
| States | Empty query lists recent runs, crews, agents and every command. A command whose control is absent (no run open, no focused approval) is listed with "Unavailable" and `aria-disabled`; Enter does nothing. No matches shows "No matching runs, crews, agents or commands." |
| Keyboard and check | Ctrl+K opens the palette with focus in the search field. Arrow keys, Page Up/Down, Home and End move the active option (`aria-activedescendant`); Enter runs it; Esc closes. Focus returns to the element that opened it. A polite status announces the result count and the active option ("3 results. Toggle panel, command, Ctrl+J."). Typing `>` limits results to commands; Help > Keyboard shortcuts opens it that way. In the menu bar Left/Right move between menus, Down opens one, Up/Down/Home/End move inside it and Esc returns to the menu button. |

### 17. Provider mark

| Contract | Requirement |
|---|---|
| Anatomy and size | `ProviderMark` from `src/app/design/ProviderMark.js`: a square slot at 16, 20 or 24px. OpenAI and OpenRouter show their own published mark, unmodified, with the variant for the current theme (no tile, border or recolor). Every other provider is a two letter monogram tile on `bg.raised`, `text.secondary`, `border.subtle`, `radius.control`. It is not interactive. `src/app/brand/providers/NOTICE.md` records the source, date, guideline, terms and file hash of each official mark and why the others are monograms. Never draw a look-alike, and add an official mark only after reading its terms. |
| Names | The mark is an image with the provider's name by default. Pass `decorative` when the provider name is written beside it, so a screen reader does not read it twice. A mark never carries meaning alone. |
| OpenRouter | Use `markFor(connectionId, modelId)` for a model row. OpenRouter models show the vendor's mark with a small "via OpenRouter" label. A vendor without a mark shows the OpenRouter tile and no label. |
| Check | Render the set at each size in both themes (`docs/design/previews/provider-marks-*.png`). Every provider id has a NOTICE entry. |

## Cross-control verification

Review each component in both themes at 1280×800 and 1920×1080, with keyboard only, a screen reader, reduced motion and 200% Windows text scaling. Verify `accent` focus remains visible, control borders use `border.control`, state is announced by word, every action has a keyboard path, and the Thread’s live updates do not repeat more than one streaming summary per two seconds. Screen-level empty, loading, error and filled states are defined by the owning screen; components above specify what each control contributes to them.
