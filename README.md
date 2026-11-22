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

Create a workspace and open **Overview → Project setup**. Describe the deliverable, choose the role that will lead planning, and name the project roles. For example, the builder can be the engineer and the reviewer can be the sales analyst. Type instructions for a role or use **Insert SKILLS.md** to copy Markdown from a local file into its saved instructions. The project brief goes to the team. Each role receives its own instructions.

Add a model connection in **Connections** and assign models in **Team**. In **Plan and graph**, the project lead can propose tasks for the owner to review. The overview shows the saved lead, assigned models, task dependencies and revisions awaiting a decision. Select a dependency to open its task.

## Review a sales dashboard

Choose **File → Import sales file** and select a UTF-8 CSV or single-sheet Excel `.xlsx` workbook. RoleCrew recognizes **Region** and **Revenue**. If the headers differ or repeat, choose the grouping and amount columns by their names and cell addresses. The original file and the mapping stay with the dashboard revision.

The dashboard opens in the main work area. Select a bar with the mouse or arrow keys to see its exact total and source cells. A **≈** marks a chart label rounded to two decimal places. For a large group, expand the source rows to inspect each contribution. **Back to task board** returns to the same task.

To ask about a figure, assign a local Ollama model to a role in **Team**, select the figure, choose the role and ask your question. The inspector keeps the original reply beside the computed total. Under each reply it compares identifiable cell amounts with the saved spreadsheet revision and shows the source address and value for each comparison. Use **Team channel** to address one role or everyone. When the figures are ready, choose **Accept this revision**. Importing a changed file with the same name reopens the dashboard for another decision.

## Project history

RoleCrew AI originated as the Agent Hub desktop work in [LocalMind](https://github.com/Swarneil1905/LocalMind). This repository was created on November 22, 2026. At the owner's request, its imported Git timeline is reconstructed across November 2–22, 2026, at three or four commits per day. The dates displayed on those commits represent that schedule. The commit messages retain each source commit's LocalMind ID and original author and committer dates. The last two commits incorporate previously uncommitted files and the repository split.

Development evidence, private planning material, and earlier build outputs are stored locally. The standalone application keeps its original internal project and assembly names for compatibility.
