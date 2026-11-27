# RoleCrew AI

RoleCrew AI is a desktop multi-agent orchestrator. You build a crew from agents (API models and coding CLIs such as Claude Code, Codex and Gemini CLI), pick one main agent and its subagents, and watch, review and approve the conversation between them.

## Build the foundation

Use Windows x64, the .NET 10 SDK and Node.js 22.12 or later in the 22 LTS line. From this checkout:

```sh
dotnet build src/core/RoleCrew.sln
cd src/app
npm ci
npm run build
npm test
npm run test:desktop
npm start
```

The desktop smoke test and launcher use the pinned Electron binary. Its first launch downloads that binary. The smoke test opens the React page in a disposable profile and checks renderer isolation.

Run the scripted agent contract with `dotnet run --project tests/RoleCrew.Tests.Contract -c Release`. Each fake agent has a YAML script with one step list per turn. The [analyst fixture](tests/RoleCrew.Tests.Contract/fixtures/analyst.yaml) streams a reply, requests permission and reports a simulated tool result. The adapter takes a clock and an ID generator from its caller. Tools and provider failures run entirely in memory.

Run the SQLite recovery suite from the repo root with `dotnet run --project tests/RoleCrew.Tests.EventStore -c Release`. It kills a worker after a file write, opens its database in a fresh process and checks whether the write is repeated.

Run `dotnet run --project tests/RoleCrew.Tests.Golden -c Release` from the repo root to compare the scripted two-agent delegation with its recorded SQLite events. To replace the reference after an intentional behavior change, append `-- --update-golden` and review the diff in `tests/RoleCrew.Tests.Golden/delegation.jsonl`.

| Path | Contents |
|---|---|
| `src/core/` | .NET solution for the domain, protocol, policy, engine, runtime adapters, workspace services, host and MCP shim |
| `src/app/` | Electron main process, sandboxed preload and React renderer |
| `schema/` | Protocol definitions and code generation, starting with #4 |
| `tests/` | Repository layout and desktop startup checks |
| `docs/adr/`, `docs/specs/`, `docs/plan/`, `docs/research/` | Architecture decisions, acceptance criteria, roadmap and research |
| `evals/` | Evaluation harness planned for #48 |

This foundation opens a window titled RoleCrew AI. The host and MCP shim build as executables and report that their transports are unavailable. Core startup, protocol calls and run controls arrive in later issues.

The original C# and Avalonia app is frozen in [`legacy/`](legacy/) as a behavior reference.

## Project history

RoleCrew AI originated as the Agent Hub desktop work in [LocalMind](https://github.com/Swarneil1905/LocalMind). This repository was created on November 22, 2026. At the owner's request, its imported Git timeline is reconstructed across November 2–22, 2026, at three or four commits per day. The dates displayed on those commits represent that schedule. The commit messages retain each source commit's LocalMind ID and original author and committer dates. The last two commits incorporate previously uncommitted files and the repository split.

Development evidence, private planning material, and earlier build outputs are stored locally. The legacy application keeps its original internal project and assembly names for compatibility.
