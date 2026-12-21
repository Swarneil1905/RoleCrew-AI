# v0.3 redesign: handoff to Codex

From 21 December 2026 Codex builds the rest of the v0.3 redesign (tracking issue #314). Claude Code built RD-01 to RD-04 and the first parts of RD-05. This file says where things stand and what to do next. `AGENTS.md` still holds every rule; nothing here relaxes one.

## Sign-off update for #313

The original sequence below records the rollout plan. PRs #323 to #329 cover the live graph and the remaining screens and policies. PRs #330 to #332 finish the Run screen. The approved Run board shows the recipient’s model as text and reports missing spend as “Cost unknown”. The [v0.3 gate](../design/mockups/v0.3/README.md) now checks all eight full screens, the component board and the Run regions. Keep #313 open until Windows CI passes on main after the owner merges the stack.

## Where the design lives

Everything is in the repo. Nothing needs the claude.ai canvas.

| Path | What it is |
|---|---|
| `docs/design/mockups/v0.3/<screen>.html` | The target page for each screen, offline, with the app's own fonts. Open it in a browser or Electron. **This is the spec.** |
| `docs/design/mockups/v0.3/<screen>.png` | The same page at 1440 x 900, for reading at a glance. `01-run-motion.png` and `05-crews-motion.png` show the only motion. |
| `docs/design/mockups/v0.3/README.md` | The match-exactly rule, the pixel gate and the token table. Read it first. |
| `docs/design/mockups/v0.3/screens.json` | Gate entries. A screen (or one region of it) is checked once its entry says `"done": true`. |
| `docs/design/mockups/v0.3/canvas/*.dc.html` | The editable canvas boards the target pages are exported from (`Main` is the Run screen). |
| `scripts/import-canvas-board.mjs` | Exports a board to a target page: `node scripts/import-canvas-board.mjs docs/design/mockups/v0.3/canvas/Main.dc.html 01-run` |
| `scripts/render-v03-targets.py` | Renders every target page to its `.png` (needs Python with Playwright and Pillow). |
| `tests/desktop/v03-screens.cjs` | How the gate reaches each screen's state in fixture mode. |
| `tests/desktop/UiFixture.cs` (`mockup-v03`) | The fixture that seeds the canvas's runs, crews and agents. |

When a target must change (the canvas shows something the engine can't do honestly, for example), change the board in `canvas/`, export it with the import script, render the `.png`, and say in the PR what changed and why. Never edit an exported `.html` by hand. Earlier examples: the run header names the workspace (Warehouse), and the bug-fix conversation follows the engine's real speaker order.

## Done

| Issue | What | PR |
|---|---|---|
| #301 RD-01 | The canvas exported as target screens, and the pixel gate | #315 |
| #302 RD-02 | Design tokens: color, type, radius, shadow, motion | #317 |
| #303 RD-03 | Component set (`src/app/design/components.jsx`) and its gallery, gate `00-components` | #318 |
| #304 RD-04 | Title bar, rail, status bar, gate `01-run-shell` | #319 |
| #305 RD-05 part 1 | Runs list, `mockup-v03` fixture, gate `01-run-list` | #320 |
| #305 RD-05 part 2 | Run header and tabs (Crew, Changes, Plan, Trace), Trace replaces the bottom panel, gate `01-run-header` | #321 |
| #305 RD-05 part 3a | Conversation header (All / To you) and messages, tool line, gate `01-run-conversation`; this handoff | #322 |

## Original work sequence

Work one issue (or one part) per branch, `codex/issue-<N>-<short-name>`, one PR each, squash merge. Each part turns on its own gate region in `screens.json`, so every PR proves its piece.

1. **#305 RD-05 part 3b: the approval card.** The compact card in the conversation on `01-run`: title, "Needs you", file and +/- counts, two-line diff, one line about what happens next, Approve / Review changes / Reject. Restyle `ApprovalRow` for the conversation with the design-system `ApprovalCard`; Native keeps its log card. Remove the temporary `.run-conversation .approval-card button` rule in `thread.css`. Gate the card's region.
2. **#305 RD-05 part 3c: the composer.** The two-row composer at the bottom of the conversation (field, then member picker, attach and send). Use the design-system `Composer`. Keep every behaviour the current composer has (recipient, guidance hint, Ctrl+Enter). Gate the region.
3. **#305 RD-05 part 4: crew graph and activity.** The Crew pane: the graph (You → lead → members, node states) and the Activity list. Move handoffs out of the conversation into Activity with their "Open in Inspector" link (see the note in `conversation-model.mjs`). Remove the old crew panel from the runs sidebar and add the "Free · local" footer. In the canvas's crew graph the bug-fix crew's main member is now `debate-skeptic` (it speaks first); update the board's labels to match the fixture. Turn on the full `01-run` gate, then close #305.
4. **#312 RD-12**, stage events first, then **#306 RD-06** (live graph: node states and connector flow from run events).
5. **#308** Home and New run, **#307** Crews, **#309** Review, **#310** Models and Settings, **#311** Native, then **#313** (walkthroughs, baselines, sign-off of every screen).
6. **#316** light-theme controls that stay dark. Fix it with #311 or on its own.

## How each piece was built (keep doing it this way)

1. Read the issue, the target `.html` and its `.png`, `docs/design/ANTI-SLOP.md` and `docs/design/copy-guide.md`.
2. Crop the region of the target you are building and compare it with a fixture screenshot of the app before writing code. Note every difference.
3. Tests first: a unit test for any new model logic (`tests/design/*.test.mjs`), and the gate entry in `screens.json` plus its open step in `v03-screens.cjs`.
4. Seed the state in the `mockup-v03` fixture from real engine behaviour (scripted agents in `UiFixture.cs`). If the canvas shows something the engine does not do, change the canvas, not the engine's honesty.
5. Build with the components in `src/app/design/components.jsx` and the tokens in `tokens.css`. Add a component there if the canvas has a pattern it lacks, styled in `components.css`.
6. Run the gate until it passes, then the rest, one Electron suite at a time (they flake when run side by side): `npm test --prefix src/app`, `node --test tests/design/*.test.mjs`, `npm run test:desktop --prefix src/app`, then `npm run build:fixture-core --prefix src/app` and each fixture suite as `node --test tests/desktop/<name>.test.cjs` for menu, home, new-run, thread, models, composer, model-picker, run-ending, sidecar and lifecycle, `node tests/desktop/screens-cli.cjs --compare`, `node --test tests/desktop/screens.cjs` and `node --test tests/desktop/compare-v03.cjs`. `test:desktop` rebuilds the normal core, so rebuild the fixture core after it.
7. Put the app screenshot beside the target crop in the PR, with each difference listed as fixed, kept (and why) or moved to an issue. Have a separate review session check the diff against the issue, the target and `ANTI-SLOP.md`.

## Known traps

- Global `button`, `label` and `input` rules in the app's base styles enlarge design-system controls. Components reset `min-height` and `min-width` (see `.rc-tabs button`, `.rc-segmented button`).
- Icons come in 16 and 20 px only. The exceptions are glyphs drawn inside a component at the canvas's size: the role glyphs in `AgentTile` and the 11 px chevron in `ExpandChip`.
- If the machine sleeps or a build is cut off, the fixture core can be left broken: the app then waits on "Core connected" and every Electron suite times out. Rebuild it with `npm run build:fixture-core --prefix src/app`.
- Renderer files stay under 250 lines and 160 characters a line (`tests/design/renderer-size.test.mjs`); put new logic in its own `*-model.mjs`.
- The gate pins the clock (`clock`) and the time zone (`timezone`, applied through CDP because Windows ignores `TZ`) for screens that show times.
- In a crew run, each speaking turn opens a new fake session, so a scripted agent can't have a second turn. Shape the crew (who is main, roster order) instead.
- With members on their own models, every member's turn has its own dispatch approval; the seed approves them in a loop.
- A dispatch approval is the core's `every_step` request. The conversation hides it once settled; writes and commands stay.
- Windows CI sometimes fails a startup or `01-run-list` on a slow runner. Rerun once; if the same test fails twice, treat it as real.
