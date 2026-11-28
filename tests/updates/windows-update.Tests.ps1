$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../../src/app/update/windows-update.ps1"
function Assert($test, $message) { if (!$test) { throw $message } }
function MustFail([scriptblock]$action) { try { & $action } catch { return }; throw 'Expected rejection.' }
Assert ((ConvertTo-ReleaseVersion '1.2.3-beta.11') -gt (ConvertTo-ReleaseVersion '1.2.3-beta.2')) 'Numeric beta order'
Assert ((ConvertTo-ReleaseVersion '1.2.3') -gt (ConvertTo-ReleaseVersion '1.2.3-beta.999')) 'Stable release order'
MustFail { ConvertTo-ReleaseVersion '../bad' }
MustFail { ConvertTo-ReleaseVersion '0.1.0-beta.2147483647' }
$bytes = [IO.MemoryStream]::new([byte[]](1..8))
$out = [IO.MemoryStream]::new()
MustFail { Copy-BoundedResponse $bytes $out 7 ([DateTime]::UtcNow.AddSeconds(5)) }
Assert ($out.Length -eq 0) 'An oversized chunk must not reach disk'
$bytes.Position = 0
MustFail { Copy-BoundedResponse $bytes $out 8 ([DateTime]::UtcNow.AddSeconds(-1)) }
Copy-BoundedResponse $bytes $out 8 ([DateTime]::UtcNow.AddSeconds(5))
Assert ($out.Length -eq 8) 'A bounded response transfers intact'
$script:applied = @()
function Install-Release($path,$appPath) { $script:applied += $path }
function Test-Launch($appPath,$version) { $version -eq '1.0.0' }
$state = Join-Path ([IO.Path]::GetTempPath()) ('rolecrew-update-' + [guid]::NewGuid())
[void][IO.Directory]::CreateDirectory($state)
try {
    $s = @{ current='1.0.0'; next='1.1.0'; root=$state; appPath='demo.exe' }
    [IO.File]::WriteAllText((Join-Path $state 'pending.new'),'incomplete prior journal')
    Invoke-ReleaseSwitch @s
    Assert (($applied -join ',') -eq ((Join-Path $state '1.1.0.exe') + ',' + (Join-Path $state '1.0.0.exe'))) 'Recover the previous executable'
    Assert (Test-Path (Join-Path $state 'blocked-1.1.0')) 'Quarantine failed build'
    Assert (!(Test-Path (Join-Path $state 'pending.json'))) 'Clear journal only after recovery'
    $script:applied = @()
    function Test-Launch($appPath,$version) { $true }
    Invoke-ReleaseSwitch -current '1.0.0' -next '1.1.1' -root $state -appPath 'demo.exe'
    Assert ($applied.Count -eq 1) 'Healthy update stays installed'
    function Test-Launch($appPath,$version) { $false }
    MustFail { Invoke-ReleaseSwitch -current '1.0.0' -next '1.2.0' -root $state -appPath 'demo.exe' }
    Assert (Test-Path (Join-Path $state 'pending.json')) 'Retain recovery journal when rollback also fails'
    'Update ordering, health checks, rollback and failure quarantine passed.'
} finally { [IO.Directory]::Delete($state,$true) }

