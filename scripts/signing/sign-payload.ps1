param([Parameter(Mandatory)][string]$ApplicationDirectory)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/signtool.ps1"
$updateDir = Join-Path $ApplicationDirectory 'resources/update'
[void][IO.Directory]::CreateDirectory($updateDir)
$worker = Join-Path $updateDir 'windows-update.ps1'
Copy-Item -LiteralPath "$PSScriptRoot/../../src/app/update/windows-update.ps1" -Destination $worker
Sign-ReleaseFile $worker
@{feed=$env:ROLECREW_UPDATE_FEED;thumbprint=$env:ROLECREW_CERTIFICATE} |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $updateDir 'config.json') -Encoding ascii
foreach ($file in Get-ChildItem -LiteralPath $ApplicationDirectory -Recurse -File) {
    if ($file.Extension -notin '.exe','.dll','.node') { continue }
    if ($file.FullName -eq (Join-Path $ApplicationDirectory 'RoleCrew AI.exe')) { continue } # builder signs the final executable
    if ($file.Name -notlike 'RoleCrew.*') {
        & $env:ROLECREW_SIGNTOOL verify /pa /q $file.FullName 2>$null
        if ($LASTEXITCODE -eq 0) { continue }
    }
    Sign-ReleaseFile $file.FullName
}

