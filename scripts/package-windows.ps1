[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [string] $Version,
    [string[]] $BuilderArgs = @()
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (-not $IsWindows) { throw 'Windows x64 packaging requires PowerShell 7 on Windows.' }
$root = (Resolve-Path "$PSScriptRoot/..").Path
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts/windows-installer' }
$out = [IO.Path]::GetFullPath($OutputDirectory)
$stageParent = Join-Path $root 'artifacts/windows-package'
$stageName = [guid]::NewGuid().ToString('N')
$stage = Join-Path $stageParent $stageName
$core = Join-Path $stage 'core'
$previousStage = $env:ROLECREW_PACKAGE_STAGE

Push-Location "$root/src/app"
try {
    $env:ROLECREW_PACKAGE_STAGE = $stageName
    npm ci --no-audit --no-fund
    npm run build
    # Keep reflection-based app DTOs and YAML bindings; trim framework assemblies in partial mode.
    # The RID-specific restore writes a separate lock under each project's obj directory.
    dotnet publish ../core/RoleCrew.Host/RoleCrew.Host.csproj -c Release -r win-x64 --self-contained `
        -p:RoleCrewWindowsPackage=true `
        -p:NuGetLockFilePath=obj/windows-package.lock.json -p:DebugType=none -o $core
    $options = @('--win', 'nsis', '--x64', '--publish', 'never', "--config.directories.output=$out")
    if ($Version) { $options += "--config.extraMetadata.version=$Version" }
    & './node_modules/.bin/electron-builder.cmd' @options @BuilderArgs
} finally {
    Pop-Location
    $env:ROLECREW_PACKAGE_STAGE = $previousStage
    if ((Test-Path -LiteralPath $stage) -and (Split-Path (Resolve-Path -LiteralPath $stage).Path) -eq $stageParent) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
