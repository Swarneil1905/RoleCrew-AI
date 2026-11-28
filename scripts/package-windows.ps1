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
$core = Join-Path $root 'artifacts/windows-package/core'

Push-Location "$root/src/app"
try {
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
} finally { Pop-Location }
