# RoleCrew AI

RoleCrew AI is a native desktop workspace for assigning AI models to project roles, following their work, and reviewing a particular revision before accepting it. The desktop app uses C# and Avalonia.

## Run locally

Install the .NET 10 SDK and run these commands from the repository root.

```sh
dotnet restore apps/agent-hub-checks/LocalMind.AgentHub.Checks.csproj --locked-mode
dotnet run --project apps/agent-hub
```

To run the regression checks, use `dotnet run --project apps/agent-hub-checks`. The [desktop pilot notes](apps/agent-hub/README.md) document the original pilot. The [Agent Hub](docs/prototypes/agent-hub/index.html) and [war room](docs/prototypes/war-room/index.html) prototypes illustrate earlier designs.

## Project history

RoleCrew AI originated as the Agent Hub desktop work in [LocalMind](https://github.com/Swarneil1905/LocalMind). This repository was created on November 22, 2026. At the owner's request, its imported Git timeline is reconstructed across November 2–22, 2026, at three or four commits per day. The dates displayed on those commits represent that schedule. The commit messages retain each source commit's LocalMind ID and original author and committer dates. The last two commits incorporate previously uncommitted files and the repository split.

Development evidence, private planning material, and earlier build outputs are stored locally. The standalone application keeps its original internal project and assembly names for compatibility.
