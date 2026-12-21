<p align="center">
  <img src="src/app/brand/rolecrew.png" alt="RoleCrew AI" width="72">
</p>

<h1 align="center">RoleCrew AI</h1>

<p align="center">
  Run a crew of AI agents on one piece of work.<br>
  Follow handoffs, review proposed edits and choose when models ask for approval.
</p>

<p align="center">
  <a href="https://github.com/Swarneil1905/RoleCrew-AI/releases/latest"><b>Download for Windows</b></a>
  &nbsp;·&nbsp;
  <a href="docs/release/v0.4-notes.md">Release notes</a>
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
  <img src="docs/assets/screens/workbench-0.4.png" alt="Workbench showing the crew graph, activity and a pending edit to Returns.cs in the conversation" width="100%">
</p>

## Overview

RoleCrew AI is a Windows desktop app for working with several AI agents at once. Give a crew a goal, follow its progress in the live graph and send a message to an agent from the conversation. Open **Review** to see requests across runs, or switch to **Native** for a table of runs and their details.

## Features

- **Mixed crews.** Put API models (Ollama, OpenAI, Anthropic, Gemini, OpenRouter, DeepSeek, Kimi) and coding CLIs (Claude Code, Codex, Gemini CLI) in one crew.
- **A lead and its subagents.** The lead plans and delegates. Subagents research, review or argue, and return typed results.
- **Model approvals.** In **Settings → General**, choose **Every call**, **Cloud only** (the default) or **Never** for new runs. **Never** allows paid cloud calls without prompting.
- **File permissions.** Your crew controls when it asks to write. Approving an edit applies only to that request. For folders without Git, agents work on a private copy until you accept changes.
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
3. Choose **Preview what will be sent** and check the destinations. Close the preview. If **Send this run’s data to** appears, confirm the listed providers. Choose **Start run** and review any requests as they appear.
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

The renderer talks through a narrow Electron bridge to a .NET 10 core over a named pipe. The core owns runs, permissions, budgets, the event log, worktrees and the key vault. It applies the run’s approval policy before calling models and supervises coding CLIs as child processes.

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
