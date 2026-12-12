<p align="center">
  <img src="src/app/brand/rolecrew.png" alt="RoleCrew AI logo" width="72">
</p>

<h1 align="center">RoleCrew AI</h1>

<p align="center">
  A Windows desktop app for running a crew of AI agents on one piece of work,<br>
  where you watch the agents talk to each other and approve the steps that matter.
</p>

<p align="center">
  <a href="https://github.com/Swarneil1905/RoleCrew-AI/actions/workflows/ci.yml"><img alt="Windows CI" src="https://github.com/Swarneil1905/RoleCrew-AI/actions/workflows/ci.yml/badge.svg"></a>
  <img alt="Platform: Windows x64" src="https://img.shields.io/badge/platform-Windows%20x64-informational">
  <img alt="Status: beta" src="https://img.shields.io/badge/status-beta-orange">
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-blue"></a>
</p>

<p align="center">
  <img src="docs/assets/screens/workbench-split.png" alt="Workbench: the thread beside the proposed diff while a write waits for approval" width="100%">
</p>
<p align="center">
  <img src="docs/assets/screens/agents.png" alt="Agents: each crew member's model, role and state, with the approval waiting" width="49%">
  <img src="docs/assets/screens/crews.png" alt="Crews: one crew with a different model per member" width="49%">
</p>
<p align="center">
  <img src="docs/assets/screens/models.png" alt="Models: connections and their status" width="49%">
  <img src="docs/assets/screens/new-run.png" alt="New run: pick a crew, a workspace and a goal" width="49%">
</p>
<p align="center">
  <img src="docs/assets/screens/native.png" alt="Native layout: the Runs table and a finished run's briefing" width="100%">
</p>
<p align="center"><sub>Sample data from the built-in showcase profile.</sub></p>

## Why RoleCrew

Most multi-agent tools either run several coding agents side by side without letting them talk, or give you a framework to script conversations in code. RoleCrew sits between the two:

- **Mixed crews.** Put API models (Ollama, OpenAI, Anthropic, Gemini, OpenRouter, DeepSeek, Kimi) and coding CLIs (Claude Code, Codex, Gemini CLI) in the same crew.
- **One main agent, many subagents.** Pick who leads. The lead plans and delegates; subagents research, review or argue, and hand back typed results.
- **The conversation is the product.** Every message, handoff, tool call and approval appears in one thread you can read, filter and replay.
- **Nothing leaves your computer unseen.** Before any call, RoleCrew shows what will be sent, to which provider, and what it will cost. Budgets stop runs instead of just warning.
- **One writer at a time.** Only one agent may change a workspace. Writers work in their own Git worktree; advisors are read only.

## Status

| | |
|---|---|
| Version | 0.3 |
| Platform | Windows 10 and 11, x64 |
| Installer | Unsigned until the owner signs it; download from [Releases](https://github.com/Swarneil1905/RoleCrew-AI/releases) or build from source |
| Latest | v0.3 makes runs end honestly, gives agents a workspace, and rebuilds New run, the Crew canvas, Models and the Diff tab ([release notes](docs/release/v0.3-notes.md)) |

## How it works

```mermaid
flowchart LR
  ui["Desktop UI<br/>Electron + React<br/>(no file, network or secret access)"]
  core[".NET 10 core<br/>runs, policy, budgets,<br/>event log, worktrees, vault"]
  models["API models<br/>Ollama and cloud providers"]
  clis["Coding CLIs<br/>Claude Code, Codex, Gemini CLI"]
  repo[("Your repo<br/>one worktree per writer")]
  ui <-- "named pipe<br/>JSON-RPC" --> core
  core -- "after preview<br/>and approval" --> models
  core -- "supervised<br/>child processes" --> clis
  clis --> repo
```

| Concept | Meaning |
|---|---|
| **Crew** | A saved team: one main agent, its subagents, a mode, an autonomy level and a budget. Stored as YAML you can keep in Git. |
| **Agent** | A Markdown file with settings: runtime, model, write access, budget and instructions. |
| **Handoff** | The main agent delegating a task to a subagent and receiving a typed result (plan, report, diff or review). |
| **Ledger** | The run's shared plan, facts, decisions and spend, kept outside any model's context. |
| **Approval** | A pause for your decision: approve, reject with a note, edit the instruction, or always allow that step for this crew. |
| **Modes** | *Delegation* (the main agent delegates through a tool) or *Huddle* (a shared thread where a selector picks who speaks next). |

## Quick start

### Requirements

- Windows 10 or 11, x64
- [Ollama for Windows](https://ollama.com/download/windows) with at least one chat model (`ollama list` shows the exact name), or an API key for a cloud provider
- Optional: Claude Code or Codex CLI, signed in, to use them as agents
- To build from source: .NET 10 SDK and Node.js 22 LTS (22.12 or newer)

### Install

Download `RoleCrew-AI-<version>-x64.exe` from [Releases](https://github.com/Swarneil1905/RoleCrew-AI/releases) and run it. It installs per user and includes the .NET core. See the [v0.3 notes](docs/release/v0.3-notes.md) for what changed.

The installer is unsigned for now, so Windows SmartScreen will warn about an unknown publisher. Compare the file's SHA-256 with the `.sha256` file on the release (`Get-FileHash <installer>`) before you choose **Run anyway**.

To build from source instead:

```powershell
dotnet build src/core/RoleCrew.sln -c Release
npm ci --prefix src/app
npm start --prefix src/app
```

### Your first run

1. Open RoleCrew AI and choose **New run**.
2. Pick the **Analyst debate** crew and your Ollama model.
3. Paste this goal:
   ```text
   Which warehouse has the higher return rate? Show your calculation and cite
   North!B2 and South!B2 exactly as written next to each result.
   North!B2 = 12 returns from 200 orders
   South!B2 = 9 returns from 90 orders
   ```
4. Choose **Preview run**, check what will be sent, and approve each step. The Analyst answers, the Skeptic checks, and the Editor writes the briefing.
5. Select the Editor's claim to see its evidence and any objections. The right answer: North had more returns, but South had the higher rate (10% versus 6%).

## Crew templates

| Template | What it does |
|---|---|
| **Bug fix** | A lead drafts a patch from the code you provide; a reviewer checks it before you accept. |
| **Analyst debate** | Analyst, Skeptic and Editor produce a briefing where each claim links to its evidence. |
| **Writer + critic** | A draft and a critique against your audience and sources. |

Build your own in **Crews**: choose the main agent, add subagents, and set each one's runtime, write access, budget and when it must ask you.

## Safety and privacy

- **Local first.** Runs, transcripts and settings stay in your Windows profile. Local models never send anything off your machine.
- **Previews and consent.** The first call to a cloud model asks for your consent, and every call shows its exact packet and estimated cost first.
- **Keys** are stored in Windows Credential Manager and read only by the core at call time; they never reach the UI, and the core removes known key values from exports. Anything you type into a goal is stored with the run, so check exports before sharing them.
- **Agents are contained.** CLI agents run as supervised child processes in their own worktree, and close with the app. Model or file text can never authorize a command or a write; only your rules and approvals can.
- **Diagnostics are off by default.** If you turn them on, you can read the local report before sharing it.

The threat model is in [docs/security/windows-beta.md](docs/security/windows-beta.md).

## Repository layout

```
src/app/        Electron shell, preload bridge and React renderer
src/core/       .NET 10 core: Domain, Engine, EventStore, Policy, Registry,
                Runtimes (Model, Codex, Acp, Fake), Workspaces, Vault, CrewMcp, Host
schema/         Protocol schema; C# and TypeScript types are generated from it
tests/          Architecture, contract, golden transcript, event store, policy,
                transport, workspace, design and desktop tests
evals/          Ten scored crew tasks with recorded baselines
docs/           ADRs, design, plans, security, release and the offline user guide
legacy/         The earlier Avalonia prototype, kept for reference only
```

## Development

Run the same gate as CI from the repository root:

```powershell
pwsh -File scripts/ci.ps1
```

It installs dependencies in locked mode, builds the core and renderer, checks layer boundaries, and runs the protocol, runtime contract, golden transcript and event store suites. Details are in [scripts/README.md](scripts/README.md). Crew evaluations are described in [evals/README.md](evals/README.md).

Contributors and coding agents start with [AGENTS.md](AGENTS.md): roles, hard rules and the definition of done.

## Documentation

| Topic | Where |
|---|---|
| Product direction and vocabulary | [docs/product/PRODUCT-SPEC.md](docs/product/PRODUCT-SPEC.md) |
| UI and UX spec | [docs/design/UI-UX-SPEC.md](docs/design/UI-UX-SPEC.md) |
| Architecture decisions | [docs/adr/](docs/adr/) |
| v0.2 UI completion plan | [docs/plan/UI-COMPLETION-PLAN.md](docs/plan/UI-COMPLETION-PLAN.md) |
| User guide (offline) | [docs/guide/index.html](docs/guide/index.html) |
| Release checklist | [docs/release/beta-checklist.md](docs/release/beta-checklist.md) |

## Roadmap

- **v0.2:** complete Workbench, Native layout, Crew canvas and Run Inspector; command palette; review inbox.
- **v0.3:** honest run endings, workspace tools for agents, cloud providers end to end, one menu bar, New run as its own view.
- **Later:** macOS build, team sharing of transcripts and crews, more agent runtimes.

## License

[MIT](LICENSE). RoleCrew grew out of the Agent Hub work in [LocalMind](https://github.com/Swarneil1905/LocalMind).
