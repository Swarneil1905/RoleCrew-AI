<p align="center">
  <img src="src/app/brand/rolecrew.png" alt="RoleCrew AI" width="72">
</p>

<h1 align="center">RoleCrew AI</h1>

<p align="center">
  Run a crew of AI agents on one piece of work. Watch them hand tasks to each other,<br>
  and approve every step that touches your files or spends your money.
</p>

<p align="center">
  <a href="https://github.com/Swarneil1905/RoleCrew-AI/releases/latest"><b>Download for Windows</b></a>
  &nbsp;·&nbsp;
  <a href="docs/release/v0.3-notes.md">Release notes</a>
  &nbsp;·&nbsp;
  <a href="docs/guide/index.html">User guide</a>
</p>

<p align="center">
  <a href="https://github.com/Swarneil1905/RoleCrew-AI/actions/workflows/ci.yml"><img alt="Windows CI" src="https://github.com/Swarneil1905/RoleCrew-AI/actions/workflows/ci.yml/badge.svg"></a>
  <img alt="Platform: Windows x64" src="https://img.shields.io/badge/platform-Windows%20x64-informational">
  <img alt="Status: beta" src="https://img.shields.io/badge/status-beta-orange">
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-blue"></a>
</p>

<p align="center">
  <img src="docs/assets/screens/workbench-split.png" alt="The thread beside a proposed diff while a write waits for approval" width="100%">
</p>

## Overview

RoleCrew AI is a desktop app for working with several AI agents at once. You pick a crew, give it a goal, and read the whole conversation as it happens: messages, handoffs, tool calls and approvals in one thread. Nothing is sent to a model, and nothing is written to your project, until you have seen it and said yes.

## Features

- **Mixed crews.** Put API models (Ollama, OpenAI, Anthropic, Gemini, OpenRouter, DeepSeek, Kimi) and coding CLIs (Claude Code, Codex, Gemini CLI) in one crew.
- **A lead and its subagents.** The lead plans and delegates. Subagents research, review or argue, and return typed results.
- **Approval before action.** Every model call shows its exact packet, provider and estimated cost first. Writes show a diff you approve or reject with a note.
- **One writer at a time.** A writer works in its own Git worktree. Advisors are read only.
- **Budgets that stop runs.** A token or cost limit ends the run instead of only warning you.
- **Honest endings.** A run says why it stopped: finished, round limit, budget, stalled, failed or stopped by you.
- **Local first.** Runs and settings stay in your Windows profile. Keys are held in Windows Credential Manager and never reach the UI.

## Download

Get `RoleCrew-AI-<version>-x64.exe` from the [latest release](https://github.com/Swarneil1905/RoleCrew-AI/releases/latest) and run it. It installs per user and includes the .NET core. Windows 10 or 11, x64.

The installer is not code-signed yet, so SmartScreen will warn about an unknown publisher. Compare the file with the `.sha256` on the release before you choose **Run anyway**:

```powershell
Get-FileHash .\RoleCrew-AI-<version>-x64.exe -Algorithm SHA256
```

You also need one model source: [Ollama](https://ollama.com/download/windows) with a chat model pulled, or an API key for a cloud provider. Claude Code or Codex CLI, signed in, are optional.

## First run

1. Choose **New run**, pick the **Analyst debate** crew and your model.
2. Paste a goal:
   ```text
   Which warehouse has the higher return rate? Cite North!B2 and South!B2.
   North!B2 = 12 returns from 200 orders
   South!B2 = 9 returns from 90 orders
   ```
3. Choose **Preview run**, check what will be sent, and approve each step.
4. Select the Editor's claim to see its evidence. South has the higher rate: 10% against 6%.

Built-in crews: **Bug fix** (a lead drafts a patch, a reviewer checks it), **Analyst debate** (a briefing where each claim links to its evidence) and **Writer + critic**. Build your own in **Crews**.

## Build from source

Requires the .NET 10 SDK and Node.js 22 LTS (22.12 or newer).

```powershell
dotnet build src/core/RoleCrew.sln -c Release
npm ci --prefix src/app
npm start --prefix src/app
```

Run the same gate as CI with `pwsh -File scripts/ci.ps1` ([details](scripts/README.md)). Contributors and coding agents start with [AGENTS.md](AGENTS.md).

## Architecture

The desktop UI (Electron and React) has no file, network or secret access. It talks over a named pipe to a .NET 10 core that owns runs, policy, budgets, the event log, worktrees and the key vault. The core calls models only after a preview and approval, and supervises coding CLIs as child processes.

```
src/app/     Electron shell, preload bridge, React renderer
src/core/    Domain, Engine, EventStore, Policy, Registry, Runtimes, Workspaces, Vault, Host
schema/      Protocol schema; C# and TypeScript types are generated from it
tests/       Architecture, contract, golden transcript, policy, design and desktop tests
evals/       Scored crew tasks with recorded baselines
docs/        Decisions, design, security, release notes and the offline user guide
```

## Documentation

| Topic | Where |
|---|---|
| Product direction | [docs/product/PRODUCT-SPEC.md](docs/product/PRODUCT-SPEC.md) |
| UI and UX spec | [docs/design/UI-UX-SPEC.md](docs/design/UI-UX-SPEC.md) |
| Architecture decisions | [docs/adr/](docs/adr/) |
| Threat model | [docs/security/windows-beta.md](docs/security/windows-beta.md) |
| User guide (offline) | [docs/guide/index.html](docs/guide/index.html) |
| Release notes | [docs/release/](docs/release/) |

## Roadmap

Windows is the only supported platform today. Next: a signed installer, a macOS build, sharing crews and transcripts with a team, and more agent runtimes.

## License

[MIT](LICENSE). RoleCrew grew out of the Agent Hub work in [LocalMind](https://github.com/Swarneil1905/LocalMind).
