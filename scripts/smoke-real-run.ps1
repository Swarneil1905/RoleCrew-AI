<#
.SYNOPSIS
Runs Single agent and Bug fix against the installed core with a real local Ollama model (#270).

.DESCRIPTION
Seeds a temporary git repository with one bug, starts the installed app's core with a throwaway
profile, runs both crews with the smallest installed Ollama model that can use tools, approves
every step and checks that a tool call finished, changes were proposed and each run ended with a
reason within 10 minutes. Writes both transcripts and smoke-result.txt to -OutDir.
Exit code: 0 pass, 1 a check failed, 2 the smoke run could not finish.

.EXAMPLE
pwsh -File scripts/smoke-real-run.ps1
pwsh -File scripts/smoke-real-run.ps1 -Model qwen3:8b -AppDirectory 'D:\RoleCrew AI'
#>
param(
    # The per-user installer puts the app in Programs\rolecrew-desktop (the package name); older notes said Programs\RoleCrew AI.
    [string] $AppDirectory = (@('rolecrew-desktop', 'RoleCrew AI') | ForEach-Object { Join-Path $env:LOCALAPPDATA "Programs\$_" } |
        Where-Object { Test-Path (Join-Path $_ 'resources\core\RoleCrew.Core.exe') } | Select-Object -First 1),
    [string] $Model = '',
    [string] $OllamaEndpoint = 'http://localhost:11434',
    [string] $OutDir = (Join-Path ([IO.Path]::GetTempPath()) "rolecrew-smoke-$(Get-Date -Format 'yyyyMMdd-HHmmss')")
)

$ErrorActionPreference = 'Stop'
$core = if ($AppDirectory) { Join-Path $AppDirectory 'resources\core\RoleCrew.Core.exe' } else { '' }
if (-not $AppDirectory -or -not (Test-Path $core)) { throw "No installed RoleCrew AI core found under $env:LOCALAPPDATA\Programs. Install the app or pass -AppDirectory." }
foreach ($tool in 'node', 'git') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool is not on PATH." }
}
try { Invoke-RestMethod -Uri "$OllamaEndpoint/api/version" -TimeoutSec 5 | Out-Null }
catch { throw "Ollama is not answering at $OllamaEndpoint. Start Ollama and try again." }

$version = (Get-Item $core).VersionInfo.ProductVersion
Write-Host "Core: $core ($version)"
& node (Join-Path $PSScriptRoot 'smoke-real-run.cjs') $core $OutDir $Model $OllamaEndpoint
$code = $LASTEXITCODE
Write-Host "Transcripts and result: $OutDir"
exit $code
