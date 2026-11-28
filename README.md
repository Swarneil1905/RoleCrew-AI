<img src="src/app/brand/rolecrew.png" alt="" width="64">

# RoleCrew AI

RoleCrew AI is a Windows desktop workbench for giving a project to a team of AI agents. You choose the crew, see what each member will receive, and follow the conversation through handoff and review.

## Install the Windows beta

Download the signed x64 installer attached to a beta on the [Releases page](https://github.com/Swarneil1905/RoleCrew-AI/releases). If there is no published beta there yet, use the source build below. The installer includes the desktop app and its .NET core. The local crew example also needs [Ollama for Windows](https://ollama.com/download/windows) and an installed chat model. Run `ollama list` to find its exact name.

## Run an analyst debate

1. Open **RoleCrew AI**. In **New run**, enter your installed Ollama model name, give the workspace a name, and select **Analyst debate**.
2. Paste the following into **Goal**.

   ```text
   Which warehouse has the higher return rate? Show your calculation and cite North!B2 and South!B2 exactly as written in parentheses next to the corresponding result.
   North!B2 = 12 returns from 200 orders
   South!B2 = 9 returns from 90 orders
   ```

3. Select **Preview run**, inspect the destination and exact packet, then approve each dispatch. The Analyst proposes an answer, the Skeptic checks it, and the Editor writes the briefing.
4. Select the Editor’s claim to inspect its evidence and any objections. North had more returns, but South had the higher rate (10% versus 6%). Check the arithmetic before accepting the briefing. The cells in this example are excerpts from the goal. A row reference opens the recorded excerpt.

## Other crews and controls

- **Bug fix** drafts a patch from code you provide, then hands it to a reviewer. The local model returns the proposed patch in the conversation.
- **Writer + critic** produces a draft and a critique against your audience and source material.
- **Crew setup** lets you edit the roster, instructions, budgets and approval rules. **Inspector** replays a recorded run and exports a transcript. Inspect transcripts before sharing them.
- In **Settings**, you can choose the light or dark layout. Diagnostic collection is off by default. If you enable it, you can inspect the local reliability report before sharing it.

If a local run stalls, check that Ollama is running, that the model tag matches `ollama list`, and that the thread has no pending approval or owner question. If a tool was interrupted mid-write, inspect the run’s reconciliation state before trying it again. The [Workbench guide](docs/guide/index.html) is viewable offline in a browser. The [User guide workflow](https://github.com/Swarneil1905/RoleCrew-AI/actions/workflows/user-guide.yml) also packages it as a downloadable artifact.

## Build from source

On Windows x64, install the .NET 10 SDK and Node.js 22.12 or newer in the 22 LTS line, then run these commands from the repository root.

```powershell
dotnet build src/core/RoleCrew.sln -c Release
npm ci --prefix src/app
npm start --prefix src/app
```

The Electron and React workbench lives in `src/app`, the .NET orchestration core in `src/core`, and the frozen Avalonia prototype in `legacy`. See the [Windows checks](scripts/README.md), [architecture decisions](docs/adr/) and [beta release checklist](docs/release/beta-checklist.md). The project originated in [LocalMind](https://github.com/Swarneil1905/LocalMind).
