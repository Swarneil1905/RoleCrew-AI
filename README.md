# RoleCrew AI

RoleCrew AI is a native desktop workspace for assigning AI models to project roles, following their work, and reviewing a particular revision before accepting it. The desktop app uses C# and Avalonia.

## Run locally

Install the .NET 10 SDK and run these commands from the repository root.

```sh
dotnet restore apps/agent-hub-checks/LocalMind.AgentHub.Checks.csproj --locked-mode
dotnet run --project apps/agent-hub
```

To run the regression checks, use `dotnet run --project apps/agent-hub-checks`. The [desktop pilot notes](apps/agent-hub/README.md) document the original pilot. The [Agent Hub](docs/prototypes/agent-hub/index.html) and [war room](docs/prototypes/war-room/index.html) prototypes illustrate earlier designs.

## Set up a project

On Windows the menus and window controls share one title bar. **Go** opens project views, **View** controls panels, and **Review** opens draft and decision actions. Choose **Commands** or press **Ctrl+K** to find a task, command, or assigned model. Choosing a model opens that role’s conversation. If two roles use the same model, each appears as a separate result.

Create a workspace and open **Agent flow → Project setup**. Describe the deliverable, choose the role that will lead planning, and name the project roles. For example, the builder can be the engineer and the reviewer can be the sales analyst. Type instructions for a role or use **Insert SKILLS.md** to copy Markdown from a local file into its saved instructions. The project brief goes to the team. Each role receives its own instructions.

Add a model connection in **Connections** and assign models in **Team**. In **Plan and graph**, the project lead can propose tasks. **Agent flow** shows each role’s configured model, current or latest task and recorded worker state. Dashed lines show team assignments. A solid arrow appears when a reviewer inspects an authored revision. Choose **Review ↗** on the arrow to read the task exchange that produced it. Older reviews remain under **Recorded handoffs**.

Select a role card or a name in **Your crew** to address that role. The **To** menu adds other roles or **Everyone**. **Selected roles** shows messages and attempts involving those recipients. **Whole task** brings the other participants back into view. Check the task above the composer, type a message, preview its destinations and send. The **Context** tab lets you inspect the actual packet or send a task for drafting and review. **Review** holds the owner’s decision. Narrow windows keep the same conversation in its own tab.

## Review a sales dashboard

Choose **File → Import sales file** and select a UTF-8 CSV or single-sheet Excel `.xlsx` workbook. RoleCrew recognizes **Region** and **Revenue**. If the headers differ or repeat, choose the grouping and amount columns by their names and cell addresses. The original file and the mapping stay with the dashboard revision.

The dashboard opens in the main work area. Select a figure with the mouse or arrow keys to see its exact total and source cells. The connected comparison follows alphabetical group order. Change the view to points or bars as needed. A **≈** marks a rounded value. **Explore chart** opens the workbook totals in a separate window. **Chart source rows** plots each amount cell contributing to the selected figure, including refunds.

To ask about a figure, assign a local Ollama model to a role in **Team**, select the figure, choose the role and ask your question. The inspector keeps the original reply beside the computed total and compares identifiable cell amounts with the saved revision. **Show source row** takes you to the cell. An analyst or chat reply containing a supported chart block gets its own chart button. Model charts display the numbers the model supplied, which can differ from the file. When the figures are ready, choose **Accept revision**. Importing a changed file with the same name reopens the dashboard for another decision.

### Chart Studio

On Windows, the app hosts its bundled React renderer in a WebView2 window. It uses the installed Evergreen WebView2 Runtime. Select a mark to inspect a value or use the arrow keys. The source table preserves workbook order and exact amount strings. Choose a group and use **Find a source row** to filter by cell address or amount. Charts load locally, including their scripts and styles. The window shows a native value list when WebView2 is unavailable. The Avalonia dashboard and source table also work independently of the renderer.

The .NET build embeds the existing bundle. After editing the React source, run `npm ci --prefix apps/chart-studio`, `npm test --prefix apps/chart-studio` and `npm run build --prefix apps/chart-studio`, then rebuild the desktop app.

## Project history

RoleCrew AI originated as the Agent Hub desktop work in [LocalMind](https://github.com/Swarneil1905/LocalMind). This repository was created on November 22, 2026. At the owner's request, its imported Git timeline is reconstructed across November 2–22, 2026, at three or four commits per day. The dates displayed on those commits represent that schedule. The commit messages retain each source commit's LocalMind ID and original author and committer dates. The last two commits incorporate previously uncommitted files and the repository split.

Development evidence, private planning material, and earlier build outputs are stored locally. The standalone application keeps its original internal project and assembly names for compatibility.
