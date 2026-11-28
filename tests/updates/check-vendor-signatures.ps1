param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../../scripts/signing/signtool.ps1"
$sdk=Get-ChildItem "${env:ProgramFiles(x86)}/Windows Kits/10/bin/*/x64/signtool.exe" | Sort-Object FullName -Descending | Select-Object -First 1
$env:ROLECREW_SIGNTOOL = $sdk.FullName
$script:signCount = 0
function Sign-ReleaseFile($file) { $script:signCount++ }
Protect-PayloadBinary (Get-Item "$Directory/unsigned.exe")
if ($signCount -ne 1) { throw 'Unsigned payload was not selected for signing.' }
Protect-PayloadBinary (Get-Item "$Directory/1.0.0.exe")
if ($signCount -ne 1) { throw 'A valid vendor signature was replaced.' }
$bytes = [IO.File]::ReadAllBytes("$Directory/1.0.0.exe")
$bytes[44] = $bytes[44] -bxor 1 # Modify a reserved DOS header byte covered by the signature.
[IO.File]::WriteAllBytes("$Directory/tampered.exe",$bytes)
$rejected = $false
try { Protect-PayloadBinary (Get-Item "$Directory/tampered.exe") }
catch { if ($_.Exception.Message -notlike 'Invalid existing embedded signature:*') {throw}; $rejected = $true }
if (!$rejected -or $signCount -ne 1) { throw 'A broken vendor signature was accepted or overwritten.' }
Write-Host 'Unsigned, valid and tampered embedded vendor signatures distinguished.'

