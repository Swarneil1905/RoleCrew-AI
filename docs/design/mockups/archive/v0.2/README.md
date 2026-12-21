# v0.2 target screens

Superseded for the redesign: the v0.3 targets in `../../v0.3/` are what issues #301 to #314 build, and a pixel gate checks them. This set stays as the record of v0.2.

Eight screens from the v0.2 clickable prototype, exported so they can be opened from the repo. Each screen has an `.html` page (open it in a browser; links between screens work) and a `.png` at 1440 x 900.

**These are the acceptance target for v0.2.** The older set in `docs/design/mockups/` shows direction only. This set is different: a UI issue that points at a screen here is done only when the app, in fixture mode at 1440 x 900, matches the screen in layout, regions, controls, states and copy. `docs/design/UI-UX-SPEC.md` still governs tokens, spacing and component behaviour. Where the two disagree, follow the spec and say so in the PR.

Every run, model, price, token count, timing and version in these screens is sample data. Do not copy it into production code; build the same states from fixtures.

| File | Screen | What must match | Issues |
|---|---|---|---|
| `01-main` | Workbench, run Thread | Grouped runs sidebar (Needs you, Running, Done today), crew list with state, run tabs, sub-tabs, filter chips, approval card with Approve / Show changes / Reject with note, composer addressed to the main agent, Ledger column, Trace panel, status bar | UI-38, UI-39, UI-44 |
| `02-diff` | Workbench, Diff | File list with counts, unified and side-by-side views, "Proposed by Lead" header, Approve write and Reject with note in the header | UI-50 |
| `03-inspector` | Workbench, Inspector | Six stats, span tree with timeline, tokens and cost columns, run checks, details pane with attributes, what was sent and what came back. The span tree fills the tab. | UI-38 |
| `04-new-run` | New run | Its own focused screen: goal, crew cards with member marks, one row per agent with a model picker grouped by provider, workspace, cost estimate and the providers that receive data | UI-34, UI-41 |
| `05-crew` | Crew canvas | Library, canvas with pan and zoom, labeled edges (delegates research, reviews diff, takes turns), agent cards with model and access chips, one inspector for the selected agent, Delegation / Huddle switch with a one-line explanation | UI-42 |
| `06-models` | Models and providers | Provider list with status, provider detail with endpoint, write-only key, Test connection with an inline result, billing note, models table with context, price, price source and on/off. Local models and CLI agents tabs. | UI-45, UI-46 |
| `07-settings` | Settings | Categories, search, layout and theme chosen separately with previews. Every row changes real behaviour. | UI-37 |
| `08-native` | Native layout | Labeled navigation, command bar, runs table with status words, detail pane with the approval message bar on top, Conversation / Plan / Changes / Trace | UI-43 |

## How to compare

1. Run `npm run test:screens --prefix src/app -- --compare --set v0.2`. It writes an `app | target` image for each screen to `artifacts/screens/compare-v02/`.
2. Or run the app in fixture mode at 1440 x 900 (`docs/design/fixtures.md`) and screenshot the same state.
3. Put the two images side by side in the PR description, then list every difference as fixed, kept on purpose (with the reason), or moved to a new issue.

Provider tiles in these screens are two-letter placeholders. The app may use official marks only where the source and licence are recorded (UI-48).

Source: the v0.2 design canvas, December 6, 2026. The canvas needs a claude.ai account; everything needed to build is in these files.
