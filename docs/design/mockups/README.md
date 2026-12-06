# UI mockups

Static exports of the design exploration, so they can be opened from the repo: each screen as an `.html` page (open it in a browser) and a `.png` at 1440 x 900. They use sample data from one run (a mixed crew fixing a CSV import bug).

**These show direction, not specification.** `docs/design/UI-UX-SPEC.md` governs layout, tokens, components and copy. Where a mockup differs from the spec (colors, spacing, avatar tiles, rounded cards), follow the spec.

| File | Direction | Status for v0.2 | Issues |
|---|---|---|---|
| `05-workbench` | IDE-grade workbench: grouped runs sidebar, run tabs with Thread, Diff, Ledger and Inspector, trace panel, status bar | **Build.** The Workbench layout. | UI-05 to UI-13 |
| `07-run-inspector` | Trace of a run: step tree with timeline, tokens, cost, details, checks | **Build** as the Inspector sub-tab (Trace pivot in Native). Widen the attribute key column; the mockup clips long keys. | UI-14 |
| `03-crew-setup` | Crew canvas: agent library, main agent and subagents, inspector | **Build**, restyled to the spec's tokens (no colored avatar tiles). | UI-15, UI-16 |
| `06-native-light` | Native layout for analysts: navigation pane, command bar, runs table, detail pane | **Build.** The Native layout, in light and dark themes. | UI-17, UI-18 |
| `04-briefing-doc` | Analyst deliverable with margin objections and evidence | Built in v0.1 inside the thread; shown first in Native's Conversation pivot for analyst runs. | UI-17 |
| `01-huddle-ledger` | First-round chat-centered layout | Not built as a frame; its thread and ledger ideas are in the Workbench. | |
| `02-mission-control` | Tiles for many parallel agents | **Build** as Agents > Live: a card per agent for each live run, a needs-attention list, and run totals. No per-agent timeline yet: the core does not record agent spans per run. | UI-33 |

Source: design canvas exploration, November 24, 2026. The canvas itself needs a claude.ai account; everything needed to build is in these files and the spec.
