# RoleCrew AI product spec

Status: v0.1 beta built (November 2026); v0.2 completes the designed UI. Owner: Swarneil.

## 1. What RoleCrew is

RoleCrew AI is a Windows desktop app for running a crew of AI agents on one piece of work. The user picks a **main agent** and its **subagents**, gives the crew a goal, and watches the agents talk to each other in one thread. The user approves the steps that matter, inspects any step after the fact, and accepts or rejects the result.

Agents can be API models (Ollama, OpenAI, Anthropic, Gemini, OpenRouter, DeepSeek, Kimi) or coding CLIs (Claude Code, Codex). Mixing both kinds in one crew, and making the agent-to-agent conversation the thing the user reviews, is what RoleCrew does that worktree runners and agent frameworks do not.

## 2. Who it is for

| User | What they need from RoleCrew |
|---|---|
| Software engineer on a small team | Hand a bug or small feature to a crew where one CLI agent writes code and another reviews it, approve the write, read the diff, accept. |
| Analyst | Ask a question of data or documents, have one agent draft and another challenge it, get a result where every claim traces to a source. (Analyst-specific views ship after the beta; the core flow works for analysts from day one.) |
| Team lead | See what each crew did, what it cost, and why, without rerunning anything. |

## 3. Product principles

These decide trade-offs. When a design choice conflicts with one, the principle wins unless an ADR says otherwise.

1. **Single writer, many advisors.** At most one agent can change a given workspace at a time. Other agents read, research, review and argue. Parallel writers are where multi-agent systems produce conflicting changes.
2. **Nothing leaves the machine unseen.** Before any call to a cloud model, the user can see exactly what will be sent, to whom, and the estimated cost. Budgets stop runs; they do not just warn.
3. **The user can always stop.** Pause and Stop are visible on every run screen and take effect within a stated deadline.
4. **Every step is explainable.** Every message, handoff, tool call, approval and cost is a recorded event that can be inspected and replayed.
5. **Definitions are files.** Agents and crews are Markdown and YAML files the user owns, can diff in Git and can share.
6. **Local first.** The app works fully offline with local models. Cloud providers are opt-in per connection.
7. **Honest copy.** The UI names real state and the next action ("Lead wants to write 2 files"), never engine internals.

## 4. Core concepts and vocabulary

Use these exact terms in code, UI and docs.

| Term | Meaning |
|---|---|
| **Agent** | A configured participant: name, kind (`model` or `cli`), runtime, model, instructions, write access, budget. Stored as a Markdown file with YAML front matter. |
| **Runtime** | How the core talks to an agent: an API provider (HTTP), Codex app-server (JSON-RPC over stdio), or an ACP agent such as Claude Code (JSON-RPC over stdio). |
| **Crew** | A saved team: one main agent, zero or more subagents, a conversation mode, an autonomy level, a budget and a workspace. Stored as a YAML file. |
| **Main agent** | The agent that receives the goal, plans, delegates and produces the final result. |
| **Subagent** | An agent the main agent can delegate to. Read only unless the crew gives it its own worktree. |
| **Run** | One execution of a crew against one goal. Has a state (see backend design) and a full event history. |
| **Turn** | One unit of work by one agent: input in, output and tool calls out. |
| **Thread** | The ordered conversation of a run: messages, handoffs, tool calls (collapsed), approvals, decisions. |
| **Handoff** | The main agent delegating a task to a subagent, and the subagent's typed result coming back. |
| **Artifact** | A typed result: `Plan`, `Report`, `Diff`, `Review`. Handoffs return artifacts, not free text. |
| **Ledger** | The run's shared memory outside any model's context: goal, facts, plan steps, decisions, progress and stall count. |
| **Approval** | A pause where the user decides: approve, reject with a note, edit the instruction, or always allow this kind of step for this crew. |
| **Dispatch preview** | What a call will send (exact packet), to which provider and model, estimated tokens and cost, and what consent it needs. |
| **Autonomy level** | Per crew: `watch_only` (agents never pause for the user), `key_steps` (pause on first write, shell commands, spawning agents, budget over 50%), `every_step`. |
| **Worktree** | A Git worktree created for one writing agent. The **write lease** says which agent may change it. |
| **Mode** | `delegation` (main agent delegates through a tool) or `huddle` (shared thread, a selector picks the next speaker). |

## 5. Main flows

### 5.1 First launch
1. App starts, finds or creates the local profile, starts the core.
2. Setup checks: Ollama reachable, Claude Code and Codex installed and signed in, Git present. Each check shows found, missing, or needs sign-in, with the action to fix it.
3. User adds at least one connection (local Ollama or a cloud key stored in Windows Credential Manager).
4. User opens a repo folder or a plain folder as the workspace.

### 5.2 Build a crew
1. Start from a template (Bug fix: write + review; Analyst brief; Writer + critic) or empty.
2. Pick the main agent; add subagents; set each agent's runtime, model, write access and budget.
3. Pick mode and autonomy level. Validation blocks saving if two agents could write the same worktree.
4. Optionally "Test with fake agents" to see the flow at zero cost.

### 5.3 Run a crew
1. User types the goal and starts the run.
2. Main agent posts a plan to the ledger, then delegates. Each handoff appears in the thread with its target, task and cost.
3. When a step needs approval, an approval row appears in the thread and the run shows "Waiting for you". The row shows who, what, which files, estimated cost and which rule caused the pause.
4. User approves, rejects with a note, or edits the instruction. The run continues.
5. Reviewer agent reviews the diff and must attach evidence (checks run) before it can approve.
6. User reads the diff and accepts or rejects the result. Accepting a code result leaves the changes on the worktree branch; RoleCrew never pushes or merges.

### 5.4 Inspect a run
Run Inspector shows every step as a tree with timing, tokens and cost, the exact packet sent, the artifact returned and the events. The transcript exports as Markdown and JSON.

## 6. Scope

**v0.1 beta (built):** everything in section 5 on Windows; API model agents (7 providers); Claude Code, Codex and Gemini CLI as agents; delegation and huddle modes; ledger; approvals; budgets; crew templates (Bug fix, Analyst debate, Writer + critic); briefing with claim-level evidence; run export and replay; opt-in diagnostics; Windows installer with signing and update checks.

**v0.2 (in progress):** the designed interface: Workbench and Native as two layouts, Crew canvas, Run Inspector as a full view, Review inbox, Agents view, command palette. See `docs/plan/UI-COMPLETION-PLAN.md`.

**Later:** macOS, team sharing of transcripts and crews, more runtimes.

## 7. Success criteria

- A new user installs, connects Ollama or one cloud key, and completes the Bug fix template run in under 15 minutes.
- Every event in a run is attributable to an agent, the user or the system, and replays to the same thread.
- Killing the app mid-run and reopening it shows the run as interrupted with saved work intact and no repeated external action.
- No secret appears in any event, log or exported transcript (automated test).
- Pause and Stop take effect within 5 seconds for API agents and 10 seconds for CLI agents.

## 8. Business direction

The repository is MIT licensed. Paid team features (shared transcripts, team budgets and policies, hosted runners, SSO) are a possible later layer; nothing in the local app depends on them.
