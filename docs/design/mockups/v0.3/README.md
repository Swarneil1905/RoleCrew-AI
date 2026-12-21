# v0.3 target screens

The component set and eight screens from the v0.3 redesign canvas, the target for issues #301 to #313 (tracking issue #314). Each screen has an offline `.html` page and a `.png` at 1440 x 900. The pages use the fonts the app bundles (`src/app/design/fonts/`), so they render the same way the app does.

**The rule for v0.3: the app matches these screens exactly.** Layout, sizes, spacing, colors, radii, type, icons, copy and order. No extra controls, no missing ones, no reworded labels. A difference that remains needs the owner's written sign-off in the PR.

Run names, agents, models, times and prices on these screens are sample data. Build the same states from fixtures; never copy the data into production code.

| File | Screen | Issue | Gate |
|---|---|---|---|
| `00-components` | Every component in each state (`tests/desktop/gallery/`) | #303 | **on** |
| `01-run` | Run: runs list, crew graph, activity, conversation | #305, #306, #316 | on, full screen and regions including shell theme checks |
| `02-home` | Home | #308 | **on** |
| `03-new-run` | New run | #308 | **on** |
| `04-review` | Review inbox | #309 | on |
| `05-crews` | Crews: node canvas, test-run bar, inspector | #307 | **on** |
| `06-models` | Models | #310 | on |
| `07-settings` | Settings | #310 | on |
| `08-native` | Native layout, light theme | #311 | on |

`01-run-motion.png` and `05-crews-motion.png` show the only motion on these screens: the dashed flow on the connector that carries the current hand-off, and the working spinner, at 0, 0.4 and 0.8 seconds. Both stop under `prefers-reduced-motion`.

## Review inbox (#309)

The board shows the single pending edit from `mockup-v03`. The file totals and patch excerpt come from the proposal recorded before the request.
The test file was already applied. The run has no recorded test result. File edits always require a one-time decision.
Only eligible model requests offer a reusable rule. The instruction, agent, crew, workspace, model, destination, prices and limits must match.

## Crew tests (#307)

Play validates the file and calls `crews.test`. The host returns the members whose rehearsal turns completed.
The bar replays setup, each returned member in order, and the passed result. Step four in the sample highlights
the challenger. The flow marks the replay position. The test does not create, review or approve a patch.
The inspector edits the saved instructions and file access. Edit model opens the full crew editor.

## Live crew layout (#306)

The 300 px viewport fits a 700 px drawing. You and the lead start at (16, 100) and (232, 80). Members occupy the right column at x = 508 in roster order from bottom to top. Their order stays fixed as turns change. All coordinates are in CSS pixels before fitting.

| Agents | Member positions and fit |
|---|---|
| 1 | You and the lead only |
| 2 | One member at y = 80, level with the lead |
| 3 | Members at y = 178 and 26 as on the Run board |
| 4 | Members at y = 240, 128 and 16 on a 352 px drawing |
| 5 | Members at y = 352, 240, 128 and 16 on a 464 px drawing |

Taller drawings shift You and the lead down by half the extra height. Fit scales the drawing to the pane and leaves the toolbar at its original size. Zoom in to read a dense crew and scroll to reach the edges.

The Run fixture records the skeptic as lead. The author requests the edit directly from You, so the amber wire passes below the lead. The next pending plan owner gets the Next label. Completed handoffs get Checked. Only the active handoff or the request awaiting your decision can flow. Pause motion and reduced motion leave the dashes and state words visible.

## The pixel gate

`npm run test:screens --prefix src/app -- --compare --set v0.3` (CI runs it on every push).

1. For each screen marked `"done": true` in `screens.json`, the test opens the app in fixture mode at 1440 x 900 and reaches the state the screen shows, using the steps in `tests/desktop/v03-screens.cjs`.
2. The same Electron then opens the target `.html` in a second window. Both pages are captured the same way: 1440 x 900 viewport, reduced motion, animations stopped, no focused field, the bundled fonts. Identical layouts therefore give identical pixels.
3. `tests/desktop/pixel-diff.cjs` compares the two. A pixel counts as changed when any channel differs by more than 16 (of 255).
4. The screen fails when more than **0.5%** of its pixels changed, or when any connected group of changed pixels is wider or taller than **8 px**. A moved edge, a new word, a wrong color, or a line of text sitting half a pixel off all make such a group. That strictness is the point: the app has to match.

Every run writes `<screen>-app.png`, `<screen>-target.png` and `<screen>-diff.png` (changes in red) to `artifacts/screens/compare-v03/`, uploaded as the `screen-gate-v03` CI artifact.

The default `--compare` uses v0.3. CI requires all eight screens and the component board at full size. The Run region checks also exercise interactions and motion. Each full comparison prints its changed pixel count and writes a 2880 × 900 PNG to `artifacts/screens/compare/` (CI artifact `screen-compare`). The app is on the left and the target on the right.

For historical comparisons only, `--compare --set v0.2` reads `../archive/v0.2/` and writes `artifacts/screens/compare-v02/`.

## Changing a target

Targets change in the canvas first, never by hand here. The boards are in `canvas/` (`Main.dc.html` is the Run screen). Edit the board, then run `node scripts/import-canvas-board.mjs docs/design/mockups/v0.3/canvas/<board>.dc.html <name>`, render the `.png` with `python scripts/render-v03-targets.py` and say in the PR what changed and why.

The same boards also live on the owner's claude.ai canvas (claude.ai/artifact/3FYATKn1qksN1BjDwpnzjM). From December 2026 the copies in `canvas/` are the ones to edit.

## Tokens

Every color on these screens is one of the values below. `src/app/design/tokens.json` holds the same names and values (#302), and `tests/design/tokens.test.mjs` checks that the two agree.

Two choices differ from the first canvas draft, for contrast (WCAG 2.2 AA): the faintest greys became `text.muted`, which passes 4.5:1 on every surface, text fields and switches use `border.control`, which passes 3:1, and the primary button is solid `accent.solid` (white text at 4.7:1) instead of a gradient.

### Color

| Token | Dark | Light |
|---|---|---|
| `bg.chrome` | `#0C0D0F` | `#F6F7F9` |
| `bg.app` | `#0E0F11` | `#F6F7F9` |
| `bg.sidebar` | `#0F1113` | `#F6F7F9` |
| `bg.surface` | `#111214` | `#FFFFFF` |
| `bg.field` | `#131518` | `#FFFFFF` |
| `bg.raised` | `#141619` | `#FFFFFF` |
| `bg.control` | `#17191D` | `#FFFFFF` |
| `bg.muted` | `#1C1F24` | `#EEF0F3` |
| `bg.pressed` | `#23262C` | `#E6E9EE` |
| `bg.selected` | `#1A2438` | `#E2EBFA` |
| `bg.hover` | `#1C1F24` | `#EEF0F3` |
| `border.subtle` | `#1C1F24` | `#E6E9EE` |
| `border.default` | `#23262C` | `#E6E9EE` |
| `border.strong` | `#2A2E35` | `#D3D8E0` |
| `border.line` | `#3A3F47` | `#C5CBD3` |
| `border.control` | `#6B7380` | `#697381` |
| `border.selected` | `#3D6FD9` | `#2F6FE0` |
| `border.accent` | `#24324D` | `#C9D9F5` |
| `icon.idle` | `#4A4F57` | `#9AA3AF` |
| `text.primary` | `#ECEEF1` | `#18202B` |
| `text.body` | `#C9CED6` | `#2B3442` |
| `text.secondary` | `#A9AFB8` | `#4B5563` |
| `text.muted` | `#8A919B` | `#5C6573` |
| `text.on-accent` | `#FFFFFF` | `#FFFFFF` |
| `text.on-waiting` | `#1A1305` | `#1A1305` |
| `accent` | `#5B9BFF` | `#245FC0` |
| `accent.text` | `#8AB6FF` | `#245FC0` |
| `accent.solid` | `#2F6FE0` | `#2F6FE0` |
| `accent.solid-hover` | `#2864CE` | `#2864CE` |
| `accent.solid-active` | `#2159BC` | `#2159BC` |
| `brand.top` | `#4A86F2` | `#4A86F2` |
| `brand.bottom` | `#2556C8` | `#2556C8` |
| `state.waiting` | `#E8B04B` | `#7A4A00` |
| `state.waiting-text` | `#F0C674` | `#7A4A00` |
| `state.waiting-border` | `#3A3324` | `#E2C98F` |
| `state.success` | `#62C98E` | `#17663A` |
| `state.success-text` | `#8BD3A8` | `#17663A` |
| `state.success-line` | `#2E5A42` | `#A7D7B8` |
| `state.danger` | `#F2827B` | `#AF252A` |
| `state.idle` | `#8A919B` | `#3F4856` |
| `diff.add.bg` | `#151E1B` | `#E3F3E7` |
| `diff.add.text` | `#9FE0B4` | `#205E35` |
| `diff.del.bg` | `#201819` | `#FBE6E5` |
| `diff.del.text` | `#F4B1AC` | `#922B28` |
| `role.author` | `#E0B062` | `#865C0F` |
| `role.reviewer` | `#7FA7EA` | `#2E5EAA` |
| `role.skeptic` | `#74C29E` | `#23784F` |
| `role.analyst` | `#A890E8` | `#6A4FC0` |
| `role.editor` | `#E08AA8` | `#A8345E` |
| `role.you` | `#C9CED6` | `#4B5563` |

### Tints

| Token | Dark | Light |
|---|---|---|
| `tint.accent` | `rgba(91,155,255,.12)` | `rgba(36,95,192,.1)` |
| `tint.waiting` | `rgba(232,176,75,.12)` | `#FDF1D8` |
| `tint.waiting-outline` | `rgba(232,176,75,.4)` | `#E2C98F` |
| `tint.success` | `rgba(98,201,142,.1)` | `#E3F3E7` |
| `tint.highlight` | `rgba(255,255,255,.16)` | `rgba(255,255,255,.16)` |

### Shape, type and motion

| Token | Value |
|---|---|
| `radius.2xs` | `2px` |
| `radius.xs` | `4px` |
| `radius.sm` | `6px` |
| `radius.md` | `8px` |
| `radius.lg` | `10px` |
| `radius.xl` | `12px` |
| `radius.2xl` | `16px` |
| `radius.pill` | `999px` |
| `type.size.10` | `10px` |
| `type.size.11` | `11px` |
| `type.size.12` | `12px` |
| `type.size.13` | `13px` |
| `type.size.14` | `14px` |
| `type.size.16` | `16px` |
| `type.size.18` | `18px` |
| `type.size.20` | `20px` |
| `type.size.34` | `34px` |
| `type.body.size` | `14px` |
| `type.body.line-height` | `20px` |
| `type.body.weight` | `450` |
| `type.body.letter-spacing` | `-0.05px` |
| `motion.flow` | `1.2s` |
| `motion.spin` | `1s` |
| `motion.dots` | `0.9s` |
| `shadow.card` | `inset 0 1px 0 rgba(255,255,255,.03), 0 12px 32px -16px rgba(0,0,0,.6)` |
| `shadow.button` | `inset 0 1px 0 rgba(255,255,255,.16), 0 1px 2px rgba(0,0,0,.3)` |
| `shadow.native` | `0 1px 2px rgba(16,24,40,.06), 0 0 0 1px var(--border-subtle)` |
| `shadow.navigation` | `0 1px 2px rgba(16,24,40,.08), 0 0 0 1px var(--border-subtle)` |
| `shadow.switch` | `0 1px 2px rgba(0,0,0,.4)` |
| `shadow.goal` | `0 24px 60px -24px rgba(0,0,0,.9)` |
| `shadow.node` | `0 8px 24px -12px rgba(0,0,0,.8)` |

Fonts: Inter (body 14/20, weight 450, letter spacing -0.05px) and JetBrains Mono for code, paths and the small uppercase type labels.
