# Windows CI

Run `pwsh -File scripts/ci.ps1` from a checkout with .NET 10 and Node 22.

The same command runs for every pull request and every push to `main` as
**Windows CI / Windows checks**, with no path filter. Commands print diagnostics
only when they fail; the first failure stops the gate.

The gate installs the three npm manifests with `npm ci`, restores the complete
core and test projects with NuGet locked mode, builds the core and renderer,
checks project and compiled assembly boundaries, and runs the architecture/CI
unit checks, protocol round trips, runtime contract, golden transcript and
event-store restart suites. Design tests in `tests/design/**/*.test.mjs` join the
gate when added. The current test harnesses are executable checks, not VSTest
projects, so they must run with `dotnet run` rather than `dotnet test`.

The compiled layer check permits adapters to use `Domain.RuntimeKind` because
it is exposed by `IAgentRuntime.Kind`. Other Domain types and forbidden direct
project references still fail the architecture checks.

Commit lockfile changes with dependency updates. To refresh NuGet locks, run
`dotnet restore src/core/RoleCrew.sln -m:1 -p:RestorePackagesWithLockFile=true --force-evaluate`
and restore any changed test project the same way. Update npm locks in their
own manifest directory.

Repository settings must require **Windows checks** before merging into `main`
when branch protection is available. On a plan without private-repository
branch protection, the owner must verify this check manually before merging.
The workflow itself cannot enforce that repository setting.

## Real-run smoke test

`pwsh -File scripts/smoke-real-run.ps1` runs Single agent and Bug fix against the
installed app's core with a real local Ollama model, on a temporary git repository
seeded with one bug. It uses a throwaway profile, so your runs and settings are not
touched. It needs Ollama running, `node` and `git` on PATH, and at least one model
that can use tools. Pass `-Model` to pick one, `-AppDirectory` for a non-default
install. It prints a pass or fail table and writes it, with both transcripts, to
`-OutDir`. Exit code 0 means every check passed.
