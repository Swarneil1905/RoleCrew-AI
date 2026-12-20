$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

# Retain diagnostics for failures without hiding native command exit codes.
function Invoke-Check {
    param([string] $Command, [string[]] $Arguments)
    $output = & $Command @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) {
        $output | ForEach-Object { Write-Host $_ }
        throw "$Command $($Arguments -join ' ') failed (exit $LASTEXITCODE)."
    }
}

Push-Location (Split-Path $PSScriptRoot)
try {
    # NuGet can create a missing lock even in locked mode on the first restore.
    foreach ($projectFile in Get-ChildItem 'src/core/*/*.csproj', 'tests/*/*.csproj' -File) {
        $lockPath = Join-Path $projectFile.DirectoryName 'packages.lock.json'
        if (-not (Test-Path -LiteralPath $lockPath -PathType Leaf)) {
            throw "Missing packages.lock.json for $($projectFile.Name). Generate and commit it before running CI."
        }
    }
    Invoke-Check npm @('ci', '--prefix', 'src/app', '--no-audit', '--no-fund')
    Invoke-Check npm @('ci', '--prefix', 'schema', '--no-audit', '--no-fund')
    Invoke-Check npm @('ci', '--prefix', 'tests/RoleCrew.Tests.Architecture', '--no-audit', '--no-fund')
    Invoke-Check dotnet @('restore', 'src/core/RoleCrew.sln', '--locked-mode', '-p:RestorePackagesWithLockFile=true', '-m:1')
    $projects = @(
        'tests/RoleCrew.Tests.Architecture/RoleCrew.LayerCheck.csproj',
        'tests/ProtocolRoundTrip/ProtocolRoundTrip.csproj',
        'tests/RoleCrew.Tests.Contract/RoleCrew.Tests.Contract.csproj',
        'tests/RoleCrew.Tests.Golden/RoleCrew.Tests.Golden.csproj',
        'tests/RoleCrew.Tests.EventStore/RoleCrew.Tests.EventStore.csproj',
        'tests/RoleCrew.Tests.Codex/RoleCrew.Tests.Codex.csproj',
        'tests/RoleCrew.Tests.Transport/RoleCrew.Tests.Transport.csproj',
        'tests/RoleCrew.Tests.Policy/RoleCrew.Tests.Policy.csproj',
        'tests/RoleCrew.Tests.Workspaces/RoleCrew.Tests.Workspaces.csproj'
    )
    foreach ($project in $projects) {
        Invoke-Check dotnet @('restore', $project, '--locked-mode', '-p:RestorePackagesWithLockFile=true', '-m:1')
        Invoke-Check dotnet @('build', $project, '-c', 'Release', '--no-restore', '-m:1', '--nologo')
    }
    Invoke-Check dotnet @('build', 'src/core/RoleCrew.sln', '-c', 'Release', '--no-restore', '-m:1', '-t:AuditRoleCrewAssembly')
    Invoke-Check dotnet @('run', '--project', 'tests/RoleCrew.Tests.Codex/RoleCrew.Tests.Codex.csproj', '-c', 'Release', '--no-build', '--no-restore')
    # A prebuild hook regenerates design tokens. Test the checkout before invoking it.
    Invoke-Check npm @('test', '--prefix', 'src/app')
    Invoke-Check node @('tests/RoleCrew.Tests.Architecture/lint-renderer.mjs')
    Invoke-Check node @('--test', 'tests/RoleCrew.Tests.Architecture/layers.test.mjs', 'tests/RoleCrew.Tests.Architecture/ci.test.mjs')
    # Design suites are supplied by #11/#15; discover every suite once they land.
    $designTests = @(Get-ChildItem tests/design -Filter '*.test.mjs' -File -Recurse -ErrorAction SilentlyContinue)
    if ($designTests.Count -gt 0) {
        Invoke-Check node (@('--test') + @($designTests.FullName))
    }
    Invoke-Check node @('--test', 'tests/desktop/transport.test.cjs')
    Invoke-Check node @('--test', 'tests/desktop/thread.test.cjs')
    Invoke-Check node @('--test', 'tests/desktop/models.test.cjs')
    Invoke-Check node @('--test', 'tests/desktop/home.test.cjs')
    Invoke-Check node @('--test', 'tests/desktop/composer.test.cjs')
    Invoke-Check node @('--test', 'tests/desktop/new-run.test.cjs')
    Invoke-Check node @('--test', 'tests/desktop/model-picker.test.cjs')
    Invoke-Check npm @('run', 'build', '--prefix', 'src/app')
    Invoke-Check node @('--test', 'tests/desktop/startup.test.cjs')
    Invoke-Check node @('--test', 'tests/desktop/workbench-ui.test.cjs')
    Invoke-Check node @('--test', 'tests/desktop/components-ui.test.cjs')
    Invoke-Check node @('--test', 'tests/desktop/sidecar.test.cjs', 'tests/desktop/lifecycle.test.cjs')
    Invoke-Check npm @('run', 'test:screens', '--prefix', 'src/app')
    # app | target images for review, uploaded as an artifact; not a pixel gate.
    Invoke-Check node @('tests/desktop/screens-cli.cjs', '--compare')
    # v0.3 pixel gate: fails when a screen marked done in docs/design/mockups/v0.3/screens.json drifts.
    Invoke-Check node @('tests/desktop/screens-cli.cjs', '--compare', '--set', 'v0.3')
    # Needs the fixture core that test:screens builds.
    Invoke-Check node @('--test', 'tests/desktop/run-ending.test.cjs', 'tests/desktop/menu.test.cjs')
    Invoke-Check npm @('test', '--prefix', 'schema')
    if (-not (Test-Path 'evals/packages.lock.json' -PathType Leaf)) {
        throw 'Missing packages.lock.json for RoleCrew.Evals.csproj.'
    }
    $evalProject = 'tests/RoleCrew.Tests.Evals/RoleCrew.Tests.Evals.csproj'
    Invoke-Check dotnet @('restore', $evalProject, '--locked-mode', '-m:1')
    Invoke-Check dotnet @('build', $evalProject, '-c', 'Release', '--no-restore', '-m:1', '--nologo')
    Invoke-Check dotnet @('run', '--project', $evalProject, '-c', 'Release', '--no-build', '--no-restore')
    foreach ($project in $projects[2..4]) {
        Invoke-Check dotnet @('run', '--project', $project, '-c', 'Release', '--no-build', '--no-restore')
    }
    Invoke-Check dotnet @('run', '--project', 'tests/RoleCrew.Tests.Policy/RoleCrew.Tests.Policy.csproj', '-c', 'Release', '--no-build', '--no-restore')
    Invoke-Check dotnet @('run', '--project', 'tests/RoleCrew.Tests.Workspaces/RoleCrew.Tests.Workspaces.csproj', '-c', 'Release', '--no-build', '--no-restore')
}
finally { Pop-Location }
