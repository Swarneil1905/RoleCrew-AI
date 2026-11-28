# The worker runs after a normal app exit. The release pipeline signs this file.
param([string]$AppPath, [string]$CurrentVersion, [int]$ParentPid, [switch]$Recover)
$ErrorActionPreference = 'Stop'

function ConvertTo-ReleaseVersion([string]$value) {
    if ($value -cnotmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-beta\.(0|[1-9]\d*))?$') {
        throw 'Invalid release version.'
    }
    $revision = [int]::MaxValue
    if ($Matches.ContainsKey(4)) {
        $revision = [int]$Matches[4]
        if ($revision -eq [int]::MaxValue) { throw 'Invalid beta number.' }
    }
    [Version]::new([int]$Matches[1],[int]$Matches[2],[int]$Matches[3],$revision)
}

function Assert-Publisher([string]$path,[string]$pin) {
    if ($pin -cnotmatch '^[A-F0-9]{40}$') { throw 'Missing publisher pin.' }
    $signature = Get-AuthenticodeSignature -LiteralPath $path
    if ($signature.Status -ne 'Valid' -or $signature.SignatureType -ne 'Authenticode' -or $signature.SignerCertificate.Thumbprint -ne $pin) {
        throw 'The update signature did not match the installed publisher.'
    }
}

function Read-Receipt([string]$path,[string]$pin) {
    Assert-Publisher $path $pin
    $line = Get-Content -LiteralPath $path -TotalCount 1
    if (!$line.StartsWith('# ')) { throw 'Invalid release receipt.' }
    $record = $line.Substring(2) | ConvertFrom-Json
    if ($record.app -cne 'RoleCrew AI' -or $record.sha256 -notmatch '^[0-9a-f]{64}$') { throw 'Invalid release receipt.' }
    [void](ConvertTo-ReleaseVersion $record.version)
    $record
}

function Copy-BoundedResponse($stream,$destination,[long]$limit,[DateTime]$deadline) {
    $buffer = New-Object byte[] 65536
    [long]$total = 0
    while ($true) {
        $ms = [int]($deadline - [DateTime]::UtcNow).TotalMilliseconds
        if ($ms -le 0) { throw 'Update download timed out.' }
        $read = $stream.ReadAsync($buffer,0,$buffer.Length)
        if (!$read.Wait($ms)) { throw 'Update download timed out.' }
        if (!$read.Result) { return }
        $total += $read.Result
        if ($total -gt $limit) { throw 'Update download exceeded its size limit.' }
        $destination.Write($buffer,0,$read.Result)
    }
}

function Download-ReleaseFile([uri]$feed,[string]$file,[string]$to) {
    if (!$feed.IsAbsoluteUri -or $feed.Scheme -ne 'https' -or $feed.UserInfo -or $feed.Query -or $feed.Fragment -or !$feed.AbsoluteUri.EndsWith('/')) {
        throw 'The update feed must be an absolute HTTPS directory.'
    }
    Add-Type -AssemblyName System.Net.Http
    $url = [uri]::new($feed,$file)
    $limit = if ($file.EndsWith('.exe')) { 768MB } else { 128KB }
    $handler = [Net.Http.HttpClientHandler]::new()
    $handler.AllowAutoRedirect = $false
    $client = [Net.Http.HttpClient]::new($handler)
    $deadline = [DateTime]::UtcNow.AddMinutes(10)
    $cancel = [Threading.CancellationTokenSource]::new([TimeSpan]::FromMinutes(10))
    $part = $to + '.download'
    try {
        for ($i=0; $i -le 5; $i++) {
            if ($url.Scheme -ne 'https' -or $url.UserInfo) { throw 'Invalid update redirect.' }
            $response = $client.GetAsync($url,[Net.Http.HttpCompletionOption]::ResponseHeadersRead,$cancel.Token).GetAwaiter().GetResult()
            try {
                if ([int]$response.StatusCode -in 301,302,303,307,308) {
                    if (!$response.Headers.Location) { throw 'Missing update redirect.' }
                    $url = [uri]::new($url,$response.Headers.Location)
                    continue
                }
                [void]$response.EnsureSuccessStatusCode()
                if ($response.Content.Headers.ContentLength -gt $limit) { throw 'Update download exceeded its size limit.' }
                $inputStream = $response.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
                $outputStream = [IO.File]::Create($part)
                try { Copy-BoundedResponse $inputStream $outputStream $limit $deadline }
                finally { $outputStream.Dispose(); $inputStream.Dispose() }
                Move-Item -LiteralPath $part -Destination $to -Force
                return
            } finally { $response.Dispose() }
        }
        throw 'Too many update redirects.'
    } finally {
        $cancel.Dispose()
        $client.Dispose()
        [IO.File]::Delete($part)
    }
}

function Get-ReleaseInstaller($feed,$record,$root,$pin) {
    $file = Join-Path $root ($record.version + '.exe')
    if (!(Test-Path -LiteralPath $file) -or (Get-FileHash -LiteralPath $file).Hash -ne $record.sha256) {
        $part = Join-Path $root 'download.part.exe'
        try {
            Download-ReleaseFile $feed ('RoleCrew-AI-' + $record.version + '-x64.exe') $part
            Assert-Publisher $part $pin
            if ((Get-FileHash -LiteralPath $part).Hash -ne $record.sha256) { throw 'Installer digest mismatch.' }
            Move-Item -LiteralPath $part -Destination $file -Force
        } finally { [IO.File]::Delete($part) }
    }
    Assert-Publisher $file $pin
    $script:installerHashes[$file] = $record.sha256
}

function Install-Release($path,$appPath) {
    $dir = Split-Path -Parent $appPath
    $handle = [IO.File]::Open($path,'Open','Read','Read')
    try {
        Assert-Publisher $path $pin
        if ((Get-FileHash -InputStream $handle).Hash -ne $script:installerHashes[$path]) { throw 'Installer changed before launch.' }
        $installer = Start-Process -FilePath $path -ArgumentList "/S /D=$dir" -PassThru -Wait
        if ($installer.ExitCode -ne 0) { throw 'Installer failed.' }
    } finally { $handle.Dispose() }
}

function Test-Launch($appPath,$version) {
    # Electron uses a dedicated temporary profile and verifies renderer + first core handshake.
    $profile = Join-Path ([IO.Path]::GetTempPath()) ('RoleCrew-probe-' + [guid]::NewGuid())
    [void][IO.Directory]::CreateDirectory($profile)
    try {
        $argsLine = '--rolecrew-update-probe=' + $version + ' --user-data-dir="' + $profile + '"'
        $probe = Start-Process -FilePath $appPath -ArgumentList $argsLine -PassThru
        if (!$probe.WaitForExit(60000)) {
            try { $probe.Kill() } catch {}
            return $false
        }
        return $probe.ExitCode -eq 73
    } finally {
        if ([IO.Path]::GetDirectoryName($profile).TrimEnd('\') -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
            [IO.Path]::GetFileName($profile) -like 'RoleCrew-probe-*') {
            Remove-Item -LiteralPath $profile -Force -Recurse -ErrorAction SilentlyContinue
        }
    }
}

function Restore-Release($current,$next,$root,$appPath) {
    [void][IO.File]::WriteAllText((Join-Path $root ('blocked-' + $next)),'Launch verification failed.')
    Install-Release (Join-Path $root ($current + '.exe')) $appPath
    if (!(Test-Launch $appPath $current)) { throw 'Rollback needs manual recovery.' }
    [IO.File]::Delete((Join-Path $root 'pending.json'))
}

function Enable-ReleaseRecovery($root,$pin,$feed) {
    $recovery = Join-Path $root 'recovery.ps1'
    Copy-Item -LiteralPath $PSCommandPath -Destination $recovery -Force
    Assert-Publisher $recovery $pin
    [IO.File]::WriteAllText((Join-Path $root 'config.json'),(@{thumbprint=$pin;feed=$feed} | ConvertTo-Json -Compress))
    $cmd = 'powershell.exe -NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File "' + $recovery + '" -Recover'
    if ($cmd.Length -gt 260) { throw 'The recovery path is too long for Windows RunOnce.' }
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Software\Microsoft\Windows\CurrentVersion\RunOnce')
    try { $key.SetValue('!RoleCrew AI update recovery',$cmd) } finally { $key.Dispose() }
}

function Disable-ReleaseRecovery {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\RunOnce',$true)
    if ($key) { try { $key.DeleteValue('!RoleCrew AI update recovery',$false) } finally { $key.Dispose() } }
}

function Invoke-ReleaseSwitch($current,$next,$root,$appPath) {
    $pending = Join-Path $root 'pending.json'
    $temp = Join-Path $root 'pending.new'
    [IO.File]::WriteAllText($temp,(@{current=$current;next=$next;appPath=$appPath} | ConvertTo-Json -Compress))
    [IO.File]::Move($temp,$pending)
    try {
        Install-Release (Join-Path $root ($next + '.exe')) $appPath
        if (!(Test-Launch $appPath $next)) { throw 'Updated Workbench failed its startup check.' }
    } catch {
        Restore-Release $current $next $root $appPath
        return
    }
    [IO.File]::Delete($pending)
    [IO.File]::Delete((Join-Path $root ($current + '.exe')))
}

function Invoke-WindowsUpdate {
    $config = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'config.json') -Raw | ConvertFrom-Json
    $pin = $config.thumbprint
    $script:installerHashes = @{}
    Assert-Publisher $PSCommandPath $pin
    if (!$Recover) {
        Assert-Publisher $AppPath $pin
        if (!$ParentPid) { throw 'Missing Workbench process.' }
        Wait-Process -Id $ParentPid -Timeout 60 -ErrorAction SilentlyContinue
        if (Get-Process -Id $ParentPid -ErrorAction SilentlyContinue) { return }
    }
    $root = Join-Path $env:LOCALAPPDATA 'RoleCrew AI\Updates'
    [void][IO.Directory]::CreateDirectory($root)
    try { $sessionLock = [IO.File]::Open((Join-Path $root 'worker.lock'),'OpenOrCreate','ReadWrite','None') } catch [IO.IOException] { return }
    try {
        $pending = Join-Path $root 'pending.json'
        if (Test-Path -LiteralPath $pending) {
            $record = Get-Content -LiteralPath $pending -Raw | ConvertFrom-Json
            $AppPath = $record.appPath
            if (![IO.Path]::IsPathRooted($AppPath) -or [IO.Path]::GetFileName($AppPath) -ne 'RoleCrew AI.exe') { throw 'Invalid recovery application.' }
            [void](ConvertTo-ReleaseVersion $record.current)
            [void](ConvertTo-ReleaseVersion $record.next)
            $receipt = Read-Receipt (Join-Path $root 'rollback.ps1') $pin
            if ($receipt.version -cne $record.current) { throw 'Rollback receipt mismatch.' }
            Get-ReleaseInstaller $config.feed $receipt $root $pin
        } else {
            if ($Recover) { Disable-ReleaseRecovery; return }
            $latestFile = Join-Path $root 'latest.ps1'
            Download-ReleaseFile $config.feed 'channel.ps1' $latestFile
            $latest = Read-Receipt $latestFile $pin
            if ((ConvertTo-ReleaseVersion $latest.version) -le (ConvertTo-ReleaseVersion $CurrentVersion)) { return }
            if (Test-Path -LiteralPath (Join-Path $root ('blocked-' + $latest.version))) { return }
            $oldFile = Join-Path $root 'rollback.ps1'
            Download-ReleaseFile $config.feed ('RoleCrew-' + $CurrentVersion + '.ps1') $oldFile
            $old = Read-Receipt $oldFile $pin
            if ($old.version -cne $CurrentVersion) { throw 'Previous release unavailable.' }
            Get-ReleaseInstaller $config.feed $old $root $pin
            Get-ReleaseInstaller $config.feed $latest $root $pin
        }
        $installLock = [IO.File]::Open((Join-Path $root 'install.lock'),'OpenOrCreate','ReadWrite','None')
        try {
            if (Get-Process -Name ([IO.Path]::GetFileNameWithoutExtension($AppPath)) -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $AppPath }) { return }
            if (Test-Path -LiteralPath $pending) { Restore-Release $record.current $record.next $root $AppPath }
            else {
                Enable-ReleaseRecovery $root $pin $config.feed
                Invoke-ReleaseSwitch $CurrentVersion $latest.version $root $AppPath
            }
            Disable-ReleaseRecovery
        } finally { $installLock.Dispose() }
    } finally { $sessionLock.Dispose() }
}

if ($MyInvocation.InvocationName -ne '.') {
    try { Invoke-WindowsUpdate } catch { Write-Error -ErrorAction Continue $_.Exception.Message; exit 1 }
}

