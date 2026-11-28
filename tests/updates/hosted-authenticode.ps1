# Only run on an ephemeral, GitHub-hosted Windows runner. Trust never changes on a developer PC.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows') {
    throw 'This trust-store fixture requires a disposable GitHub-hosted Windows runner.'
}
. "$PSScriptRoot/../../src/app/update/windows-update.ps1"
$dir = Join-Path $env:RUNNER_TEMP ('rolecrew-update-check-' + [guid]::NewGuid())
[void][IO.Directory]::CreateDirectory($dir)
$cert = New-SelfSignedCertificate -Subject 'CN=RoleCrew CI fixture' -Type CodeSigningCert -CertStoreLocation Cert:/CurrentUser/My
$pin = $cert.Thumbprint
$trust = [Security.Cryptography.X509Certificates.X509Store]::new('Root','CurrentUser')
$trust.Open('ReadWrite')
try {
    $trust.Add($cert)
    function Write-Signed([string]$file) {
        $s = Set-AuthenticodeSignature -LiteralPath $file -HashAlgorithm SHA256 -Certificate $cert
        if ($s.Status -ne 'Valid') { throw "Fixture signing failed: $($s.Status)" }
    }
    function Reject([scriptblock]$fn) { try { & $fn } catch { return }; throw 'Untrusted input accepted.' }
    function Compile([string]$code,[string]$file) {
        $source = Join-Path $dir 'build.cs'
        [IO.File]::WriteAllText($source,$code)
        & "$env:windir/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:winexe "/out:$file" $source
        if ($LASTEXITCODE -ne 0) { throw 'Fixture compilation failed.' }
        Write-Signed $file
    }
    # Tiny signed PE fixtures use the same NSIS silent /D= and app-probe contracts.
    $install = Join-Path $dir 'Workbench'
    [void][IO.Directory]::CreateDirectory($install)
    $appPath = Join-Path $install 'RoleCrew AI.exe'
    $script:installerHashes = @{}
    foreach ($build in @('1.0.0','1.1.0','1.2.0')) {
        $exitCode = if ($build -eq '1.1.0') { 7 } else { 73 }
        $app = Join-Path $dir "$build-app.exe"
        Compile ('class MainApp { static int Main(string[] args) { return args.Length == 2 && args[0] == "--rolecrew-update-probe=' + $build + '" ? ' + $exitCode + ' : 2; } }') $app
        $installer = Join-Path $dir "$build.exe"
        Compile ('using System; using System.IO; using System.Reflection; class Installer { static int Main(string[] a) { if(a.Length<2 || a[0]!="/S") return 1; var dir=String.Join(" ",a,1,a.Length-1).Substring(3); var payload=Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),"' + $build + '-app.exe"); File.Copy(payload,Path.Combine(dir,"RoleCrew AI.exe"),true); return 0; } }') $installer
        $file = Join-Path $dir "$build.ps1"
        $sha = (Get-FileHash -LiteralPath $installer).Hash
        Set-Content -LiteralPath $file -Encoding ascii -Value ('# {"app":"RoleCrew AI","version":"' + $build + '","sha256":"' + $sha + '"}')
        Write-Signed $file
        $r = Read-Receipt $file $pin
        Get-ReleaseInstaller 'https://invalid.example/' $r $dir $pin # already cached
        Reject { Assert-Publisher $file ('0'*40) }
        Add-Content -LiteralPath $file -Value '# modified'
        Reject { Read-Receipt $file $pin }
    }
    Copy-Item -LiteralPath (Join-Path $dir '1.0.0-app.exe') -Destination $appPath
    Invoke-ReleaseSwitch -current '1.0.0' -next '1.1.0' -root $dir -appPath $appPath
    if (!(Test-Launch $appPath '1.0.0') -or !(Test-Path "$dir/blocked-1.1.0")) { throw 'Previous signed release did not recover.' }
    Invoke-ReleaseSwitch -current '1.0.0' -next '1.2.0' -root $dir -appPath $appPath
    if (!(Test-Launch $appPath '1.2.0')) { throw 'Verified update did not remain installed.' }
    Write-Host 'Authenticode pin, tampered receipt rejection, real process health check, rollback and successful install passed.'
} finally {
    $trust.Remove($cert)
    $trust.Close()
    Remove-Item -LiteralPath ("Cert:/CurrentUser/My/" + $pin) -DeleteKey
}

