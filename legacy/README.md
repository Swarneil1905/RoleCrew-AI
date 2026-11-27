# Legacy Avalonia app (reference only)

This folder holds the original RoleCrew AI desktop app (C# and Avalonia) and its native checks. It is frozen.

- Do not add features or fix bugs here. New work goes in `src/core`, `src/app` and `schema/`.
- Do not copy its file or class structure into the new code. Port behavior instead: write the behavior as a spec in `docs/specs/` and a test in the new code, then implement it there.
- The checks in `agent-hub-checks/` are the best record of what the old app did. Use them as a source for acceptance specs.

## What is here

| Folder | Contents |
|---|---|
| `agent-hub/` | Avalonia desktop app |
| `agent-hub-core/` | Domain, stores and model clients used by the app |
| `agent-hub-worker/` | Worker process the app starts beside itself |
| `agent-hub-checks/` | Native regression checks (console runner) |
| `chart-studio/` | React chart renderer hosted in WebView2 |
| `Directory.Build.props` | Shared build settings for the projects above |

## Run it

Install the .NET 10 SDK to launch the app. The full checks also use Git and Node.js. From the repository root:

```sh
dotnet restore legacy/agent-hub-checks/LocalMind.AgentHub.Checks.csproj --locked-mode
dotnet run --project legacy/agent-hub
```

Run the checks:

```sh
dotnet build legacy/agent-hub-checks/LocalMind.AgentHub.Checks.csproj -c Debug --no-restore
dotnet run --project legacy/agent-hub-checks -c Debug --no-build
```

Chart Studio (only needed after editing its React source, then rebuild the app):

```sh
npm ci --prefix legacy/chart-studio
npm test --prefix legacy/chart-studio
npm run build --prefix legacy/chart-studio
```

The app's own notes are in [agent-hub/README.md](agent-hub/README.md).

## CI

To build the frozen app and run its checks on Windows, open **Actions → Legacy – Agent Hub → Run workflow** and choose the branch to check.

## Out of MVP scope

These legacy features are not part of the RoleCrew AI MVP and will not be ported for the December 24 release:

- **Sales dashboard**: importing a sales CSV or `.xlsx` file, mapping columns, reviewing figures and accepting a dashboard revision.
- **Chart Studio**: the WebView2 chart window and the `chart-studio/` React renderer.

They may return later as an analyst crew template. See `docs/plan/ROADMAP.md`.

## How the legacy app works

This guide is kept from the old root README. It describes the frozen app, not the new one.

### Set up a project

On Windows the menus and window controls share one title bar. **Go** opens project views, **View** controls panels, and **Review** opens draft and decision actions. Choose **Commands** or press **Ctrl+K** to find a task, command, or assigned model. Choosing a model opens that role’s conversation. If two roles use the same model, each appears as a separate result.

Create a workspace and open **Agent flow → Project setup**. Describe the deliverable, choose the role that will lead planning, and name the project roles. For example, the builder can be the engineer and the reviewer can be the sales analyst. Type instructions for a role or use **Insert SKILLS.md** to copy Markdown from a local file into its saved instructions. The project brief goes to the team. Each role receives its own instructions.

Add a model connection in **Connections** and assign models in **Team**. In **Plan and graph**, the project lead can propose tasks. **Agent flow** shows each role’s configured model, current or latest task and recorded worker state. Dashed lines show team assignments. A solid arrow appears when a reviewer inspects an authored revision. Choose **Review ↗** on the arrow to read the task exchange that produced it. Older reviews remain under **Recorded handoffs**.

Select a role card or a name in **Your crew** to address that role. The **To** menu adds other roles or **Everyone**. **Selected roles** shows messages and attempts involving those recipients. **Whole task** brings the other participants back into view. Check the task above the composer, type a message, preview its destinations and send. The **Context** tab lets you inspect the actual packet or send a task for drafting and review. **Review** holds the owner’s decision. Narrow windows keep the same conversation in its own tab.

### Review a sales dashboard

Choose **File → Import sales file** and select a UTF-8 CSV or single-sheet Excel `.xlsx` workbook. RoleCrew recognizes **Region** and **Revenue**. If the headers differ or repeat, choose the grouping and amount columns by their names and cell addresses. The original file and the mapping stay with the dashboard revision.

The dashboard opens in the main work area. Select a figure with the mouse or arrow keys to see its exact total and source cells. The connected comparison follows alphabetical group order. Change the view to points or bars as needed. A **≈** marks a rounded value. **Explore chart** opens the workbook totals in a separate window. **Chart source rows** plots each amount cell contributing to the selected figure, including refunds.

To ask about a figure, assign a local Ollama model to a role in **Team**, select the figure, choose the role and ask your question. The inspector keeps the original reply beside the computed total and compares identifiable cell amounts with the saved revision. **Show source row** takes you to the cell. An analyst or chat reply containing a supported chart block gets its own chart button. Model charts display the numbers the model supplied, which can differ from the file. When the figures are ready, choose **Accept revision**. Importing a changed file with the same name reopens the dashboard for another decision.

#### Chart Studio

On Windows, the app hosts its bundled React renderer in a WebView2 window. It uses the installed Evergreen WebView2 Runtime. Select a mark to inspect a value or use the arrow keys. The source table preserves workbook order and exact amount strings. Choose a group and use **Find a source row** to filter by cell address or amount. Charts load locally, including their scripts and styles. The window shows a native value list when WebView2 is unavailable. The Avalonia dashboard and source table also work independently of the renderer.

