# RoleCrew engineering handoff

## Windows beta · issues 51–57

PRs #102–#106 landed on main through `b5ede32`. The beta branches target main individually. Use **Squash and merge** in issue order:

| Issue | PR | Contents |
| --- | --- | --- |
| #51 | [#108](https://github.com/Swarneil1905/RoleCrew-AI/pull/108) | Windows installer, embedded core, logo and clean-runner install test |
| #52 | [#112](https://github.com/Swarneil1905/RoleCrew-AI/pull/112) | Publisher signing, updates and rollback |
| #53 | [#107](https://github.com/Swarneil1905/RoleCrew-AI/pull/107) | Opt-in local reliability report |
| #54 | [#111](https://github.com/Swarneil1905/RoleCrew-AI/pull/111) | Shipped bug-fix, analyst and writing crews |
| #55 | [#110](https://github.com/Swarneil1905/RoleCrew-AI/pull/110) | Offline Workbench guide and Windows docs build |
| #56 | [#109](https://github.com/Swarneil1905/RoleCrew-AI/pull/109) | Windows beta threat model and bounded MCP requests |
| #57 | [#113](https://github.com/Swarneil1905/RoleCrew-AI/pull/113) | User README, signed clean-install release gate and publication checklist |

The Windows package PR produces an unsigned CI installer. The customer release needs a timestamped, CA-issued publisher signature, a source-bound signed receipt and the owner-approved HTTPS update feed. Keep #52 pending publisher verification and #57 pending actual publication. After merging, use the [beta checklist](../release/beta-checklist.md). The publication workflow checks the four main-branch runs, installs the exact signed candidate on a separate clean Windows runner, and rechecks the draft and source SHA before publishing.

In the integrated Windows Workbench, local Gemma calculated North’s 6% and South’s 10% correctly on both attempts. It paraphrased the cell names on the first attempt, so the briefing could not resolve the citations. With the README’s explicit instruction to retain each sheet and cell name, selecting the Editor’s conclusion opened both owner-supplied excerpts. Headings and prose without citations may still be flagged for evidence.

After publication, use `/brag` with the released Workbench and fictional warehouse returns from the README. North has 12 returns from 200 orders and South has 9 from 90. Show the analyst, skeptic and editor working, then select the Editor’s return-rate claim to reveal the evidence. Capture real UI, include the RoleCrew logo, and record which model produced the briefing. Delivery is an upload-ready video, poster and share copy.

## Earlier handoff for issues 46–50

PRs #97–#101 landed on main through `d151f98`. Their issues are Done / Merged. The owner merges the next five PRs with **Squash and merge** in the order below. Each PR targets main. The local worktrees are under `artifacts/worktrees/issue-N` on branches named `codex/issue-N`.

| Issue | Pull request and Windows checks | Scope |
| --- | --- | --- |
| #46 | [#102](https://github.com/Swarneil1905/RoleCrew-AI/pull/102) | Round limits, explicit completion and durable questions on repeated contributions |
| #47 | [#103](https://github.com/Swarneil1905/RoleCrew-AI/pull/103) | Shipped Analyst, Skeptic and Editor preset |
| #48 | [#104](https://github.com/Swarneil1905/RoleCrew-AI/pull/104) | Ten scored local evaluations with deterministic and Ollama baselines |
| #49 | [#105](https://github.com/Swarneil1905/RoleCrew-AI/pull/105) | Native light navigation, runs table, run details and owner requests |
| #50 | [#106](https://github.com/Swarneil1905/RoleCrew-AI/pull/106) | Briefing, claim-level evidence, reviewer objections and device-local acceptance |

The PR descriptions record the reviewed heads, Windows jobs and sequential squash verification. After merging, verify the five squash commits on main and change their Kanban Delivery field to Merged. The active checkout, local CI logs and live desktop evidence for this batch are under `artifacts/batch-46-50/`.

The eval report under `evals/` records 3/10 correct with local `qwen2.5:1.5b` and 9/10 with the deterministic fixture. Each baseline recorded 20 turns. The briefing links to owner-supplied excerpts. It requires review of each claim and flags unresolved sources before acceptance.

## Earlier handoff for issues 36–40

Codex took over issues #36–#40 after Claude's initial implementation. Swarneil owns the merge. The PRs target the same main branch. For this batch, select **Create a merge commit** and merge in this order:

| Order | Pull request | Issue |
| --- | --- | --- |
| 1 | [#92](https://github.com/Swarneil1905/RoleCrew-AI/pull/92) | #36 saved crews and writer validation |
| 2 | [#94](https://github.com/Swarneil1905/RoleCrew-AI/pull/94) | #37 typed handoff artifacts, consent and integrity |
| 3 | [#95](https://github.com/Swarneil1905/RoleCrew-AI/pull/95) | #40 named-crew autonomy and budgets |
| 4 | [#93](https://github.com/Swarneil1905/RoleCrew-AI/pull/93) | #39 durable ledger and stall recovery |
| 5 | [#96](https://github.com/Swarneil1905/RoleCrew-AI/pull/96) | #38 crew tools and integrated Workbench |

A normal merge rehearsal from `2907046` preserved the shared commits. A separate squash rehearsal produced conflicts at #95.

In the Windows Workbench on November 28, 2026, a local `qwen2.5:1.5b` lead delegated to a `gemma3:4b` analyst. The owner reviewed the lead, worker and continuation packets. Run `3018946df12145c3b535eb658c0bdf81` produced a report with `120 + (-20) = 100`, cited `Sales!D7` and `Sales!D8`, and identified the worker's events 15–47. The two example cell values came from the owner's prompt. Workbook import and source-cell navigation belong to the spreadsheet journey.

The shipped CLI relay check opens a real Windows pipe, lists five tools and posts a message to the analyst in a disposable run. It uses a fixture runtime. The Codex model adapter has subprocess coverage. Workbench model inference currently supports host-managed Ollama calls with an approved packet and cap for each dispatch.

## Where the product stands

The owner wants to give a crew a real project, see who is working, talk to one agent or the team, inspect the deliverable, and trace a surprising result back to its source. The spreadsheet dashboard is the first product journey. The current Workbench uses Electron and React with a separate .NET 10 core. The Avalonia app under `legacy/` and the two prototypes under `docs/prototypes/` are design and behavior references. Keep the Workbench compact, use its design tokens, and show real recorded activity.

Main at `2907046` contains PRs #87 through #91. The complete combined Windows suite passed in the previous handoff. GitHub Windows checks and independent reviews passed on the five final PR heads. Issues #21–#35 have shipped. Leave #9 In Progress until Windows CI can actually be required.

| Available today | Boundary to carry forward |
| --- | --- |
| SQLite journal, replay, leases, stop/resume, dispatch consent and budget checks | Preserve restart behavior, fencing, recorded decisions and credential scrubbing. |
| Codex app-server and pinned Claude/Gemini ACP adapters | Real startup handshakes were verified. Turn, tool and approval tests used protocol peers. The Workbench New Run form launches Ollama. |
| Workbench thread, approval packet viewer, diff and per-agent output | Windows Electron tests exercised the controls. Output shows running tools and captures command text at completion. |
| File-backed agent registry with validate/list/get/save | Reads user and repository definitions and imports Claude agent files. Repository scope currently uses the host working directory. Saving an import preserves the source. |
| Scripted delegation golden trace and isolated writer worktrees | Exercise the production host paths as well as the deterministic fixtures. Distinguish each in the handback. |

Start with `CLAUDE.md`, `docs/plan/ROADMAP.md`, `docs/adr/`, `docs/specs/agent-library.md`, `docs/specs/run-lifecycle.md`, `docs/specs/dispatch-policy.md` and `docs/specs/workspaces.md`. The actual issue bodies carry the acceptance criteria. Some older issue footers refer to planning files absent from the current checkout.

## Batch verification

The PR descriptions link the final Windows checks. The Golden suite uses deterministic runtime fixtures to exercise ledger stalls, questions, worker receipts and all three autonomy levels. The recovery suite covers owner rejection during an active turn, unexpired and expired leases, host shutdown and write reconciliation. Each fix received a separate review. The integrated branch also contains the desktop handoff inspector and keyboard-accessible event details.

The five feature branches are `codex/36-crew-definition`, `codex/37-delegate-artifacts`, `codex/40-autonomy-levels`, `codex/39-ledger-service` and `codex/38-crew-mcp`. PR #96 includes the combined tree. Each PR points at main. After the owner merges all five, verify the PR merge commits on main and update the board's Delivery field to Merged.

## Delivery and resumption

1. Read the [Kanban](https://github.com/users/Swarneil1905/projects/2), current PR heads and worktree status before starting or resuming. Move each issue to In Progress when its worker starts. Use one feature branch per issue from current main. The owner keeps merge control.
2. Write a failing acceptance test, implement through the normal entry point, and run focused checks. Generate the C# and TS bindings from `schema/protocol.schema.json` when the wire contract changes. Keep fixtures out of production paths.
3. Open one PR per issue with base `main`, `Closes #N`, test evidence and remaining limits. Fix fresh-review findings and obtain a verdict on the final change. Inspect the named hosted **Windows checks** job on the current head before moving a card to **Done / Verified locally**.
4. In a disposable checkout, rehearse the owner’s chosen merge method and check whether another enabled GitHub merge method would introduce conflicts. Run `pwsh -NoProfile -File scripts/ci.ps1` on the combined tree. Previously, stacked PRs merged into retired parents, and ordinary test merges missed a shared-file squash conflict. Record the tested merge order.
5. Update this handoff when stopping or transferring ownership. Record each issue's branch/worktree, PR and head SHA, fresh verdict, CI run and board state, plus the next action or blocker. Cite the evidence for live model calls, protocol fixtures, desktop UI checks and anything still unverified. Keep credentials and private inputs out of this file. After the owner merges, verify the commits on main and set delivery to **Merged**.
