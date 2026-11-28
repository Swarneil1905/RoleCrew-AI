# RoleCrew engineering handoff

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

Main at `2907046` contains PRs #87 through #91. The complete combined Windows suite passed in the previous handoff. GitHub Windows checks and independent reviews passed on the five final PR heads. Issues #21â€“#35 have shipped. Leave #9 In Progress until Windows CI can actually be required.

| Available today | Boundary to carry forward |
| --- | --- |
| SQLite journal, replay, leases, stop/resume, dispatch consent and budget checks | Preserve restart behavior, fencing, recorded decisions and credential scrubbing. |
| Codex app-server and pinned Claude/Gemini ACP adapters | Real startup handshakes were verified. Turn, tool and approval tests used protocol peers. The Workbench New Run form launches Ollama. |
| Workbench thread, approval packet viewer, diff and per-agent output | Windows Electron tests exercised the controls. Output shows running tools and captures command text at completion. |
| File-backed agent registry with validate/list/get/save | Reads user and repository definitions and imports Claude agent files. Repository scope currently uses the host working directory. Saving an import preserves the source. |
| Scripted delegation golden trace and isolated writer worktrees | Exercise the production host paths as well as the deterministic fixtures. Distinguish each in the handback. |

Start with `CLAUDE.md`, `docs/plan/ROADMAP.md`, `docs/adr/`, `docs/specs/agent-library.md`, `docs/specs/run-lifecycle.md`, `docs/specs/dispatch-policy.md` and `docs/specs/workspaces.md`. The actual issue bodies carry the acceptance criteria. Some older issue footers refer to planning files absent from the current checkout.

## Current batch

Use five implementation subagents, one issue and worktree per agent. Coordinate shared protocol fields and the delegation/ledger interfaces before overlapping edits. Give fresh reviewers the issue, base and head SHA, and test entry points. Each reviewer works independently of the author.

| Issue | Deliverable and starting point |
| --- | --- |
| [#36](https://github.com/Swarneil1905/RoleCrew-AI/issues/36) | Load and validate a crew file with one main agent, named subagents, delegation or huddle mode, and exactly one writer per worktree. Start with the registry, workspace manager and generated crew RPCs. The prepared local branch is `codex/36-crew-definition`. |
| [#37](https://github.com/Swarneil1905/RoleCrew-AI/issues/37) | Give the main agent `delegate(agent, task, inputs)`. Validate Plan, Report, Diff and Review artifacts against schemas and link each handoff to its full trace. Start with `DelegationRound.cs` and the Golden suite. |
| [#38](https://github.com/Swarneil1905/RoleCrew-AI/issues/38) | Expose `post_message`, `delegate`, `request_review`, `update_ledger` and `ask_human` to CLI agents through the crew MCP server. Bind authority to the originating run and exercise rejection across two disposable runs. Inspect the CrewMcp and McpShim projects. |
| [#39](https://github.com/Swarneil1905/RoleCrew-AI/issues/39) | Persist the task ledger (goal, facts, plan, decisions) and progress ledger (step status, stall count, next speaker). At three stalls, re-plan or ask the owner. Verify behavior across replay or restart. |
| [#40](https://github.com/Swarneil1905/RoleCrew-AI/issues/40) | Implement per-crew Watch only, Approve key steps and Approve everything. Cover first write, agent spawn, shell command and budget crossing 50%. Integrate the existing approval journal and dispatch policy. |

## Coordination contract for #36â€“#40

Every branch starts from `origin/main` at `2907046` and must squash-merge cleanly in the rehearsed order. To keep the five PRs independent, each issue owns its files and calls the others only through what main already has.

| Shared point | Owner | Rule for the others |
| --- | --- | --- |
| `src/core/RoleCrew.Domain/AutonomyLevel.cs` | #36 and #40 | Both add the byte-identical file below so the squash merges add/add cleanly. Change it only by coordinator decision, in both branches. |
| Crew file parser, validator and `crews.*` handlers | #36 | YAML key `autonomy: watch-only \| approve-key-steps \| approve-everything`, default `approve-key-steps`. |
| `DelegationRound.cs`, artifact schemas, handoff-to-trace links | #37 | #38 forwards `delegate` to the existing delegation path and does not reimplement it. |
| `RoleCrew.CrewMcp`, `RoleCrew.McpShim`, run-scoped tool authority | #38 | Tools write the existing wire events (`LedgerUpdated`, `UserPosted`, approvals). After #37 and #39 land, rebase #38 and route through their services. |
| Ledger service and stall counting | #39 | Reads and writes `LedgerUpdated` events. Calls the approval API that main has today and does not edit `RunApprovals.cs`. |
| `RunApprovals.cs`, `DispatchPolicy.cs`, autonomy gating | #40 | Takes the autonomy level as an input. Once #36 lands, run start reads it from the crew file. |
| `schema/protocol.schema.json` and generated bindings | coordinator | Ask the coordinator before editing. Append new defs and methods at the end of their lists, then regenerate. |
| `RunService.cs`, `HostMethods.cs` | shared | Keep edits small and list them in the PR body. New tests go in new files. |

```csharp
namespace RoleCrew.Domain;

// Per-crew rule for when a run stops to ask the owner (crew files #36, approval gating #40).
public enum AutonomyLevel
{
    WatchOnly,
    ApproveKeySteps,
    ApproveEverything,
}
```

## Delivery and resumption

1. Read the [Kanban](https://github.com/users/Swarneil1905/projects/2), current PR heads and worktree status before starting or resuming. Move each issue to In Progress when its worker starts. Use one feature branch per issue from current main. The owner keeps merge control.
2. Write a failing acceptance test, implement through the normal entry point, and run focused checks. Generate the C# and TS bindings from `schema/protocol.schema.json` when the wire contract changes. Keep fixtures out of production paths.
3. Open one PR per issue with base `main`, `Closes #N`, test evidence and remaining limits. Fix fresh-review findings and obtain a verdict on the final change. Inspect the named hosted **Windows checks** job on the current head before moving a card to **Done / Verified locally**.
4. In a disposable checkout, rehearse the owner’s chosen merge method and check whether another enabled GitHub merge method would introduce conflicts. Run `pwsh -NoProfile -File scripts/ci.ps1` on the combined tree. Previously, stacked PRs merged into retired parents, and ordinary test merges missed a shared-file squash conflict. Record the tested merge order.
5. Update this handoff when stopping or transferring ownership. Record each issue's branch/worktree, PR and head SHA, fresh verdict, CI run and board state, plus the next action or blocker. Cite the evidence for live model calls, protocol fixtures, desktop UI checks and anything still unverified. Keep credentials and private inputs out of this file. After the owner merges, verify the commits on main and set delivery to **Merged**.

At transfer, #36â€“#40 were open and their cards were Todo. No code or CI evidence for those five issues is claimed in this starting snapshot. Until the #36 branch lands, workers in sibling worktrees can read this handoff from the prepared #36 worktree.
