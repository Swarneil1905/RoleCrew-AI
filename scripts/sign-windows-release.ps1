[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{40}$')][string]$CertificateThumbprint,
    [Parameter(Mandatory)][uri]$Feed,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [uri]$TimestampServer = 'http://timestamp.digicert.com'
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../src/app/update/windows-update.ps1"
. "$PSScriptRoot/signing/signtool.ps1"
[void](ConvertTo-ReleaseVersion $Version)
$sourceCommit = git -C "$PSScriptRoot/.." rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $sourceCommit -cnotmatch '^[a-f0-9]{40}$') { throw 'Cannot identify the release commit.' }
$changes = git -C "$PSScriptRoot/.." status --porcelain
if ($LASTEXITCODE -ne 0 -or $changes) { throw 'Sign from a clean release checkout.' }
if (!$Feed.IsAbsoluteUri -or $Feed.Scheme -ne 'https' -or $Feed.UserInfo -or $Feed.Query -or $Feed.Fragment -or !$Feed.AbsoluteUri.EndsWith('/')) {
    throw 'Supply a public HTTPS directory ending in /.'
}
$pin = $CertificateThumbprint.ToUpperInvariant()
$cert = Get-ChildItem Cert:/CurrentUser/My -CodeSigningCert | Where-Object Thumbprint -eq $pin | Select-Object -First 1
if (!$cert -or !$cert.HasPrivateKey -or !$cert.Verify() -or $cert.Subject -eq $cert.Issuer) {
    throw 'A trusted, CA-issued signing certificate with an accessible private key is required.'
}
$tool = Get-Command signtool.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
if (!$tool) {
    $bin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
    $sdk = Get-ChildItem -LiteralPath $bin -Directory | Where-Object Name -match '^10\.\d+\.\d+\.\d+$' |
        Sort-Object { [Version]$_.Name } -Descending | Where-Object {Test-Path "$($_.FullName)/x64/signtool.exe"} | Select-Object -First 1
    if (!$sdk) { throw 'Install the Windows SDK signing tools.' }
    $tool = Join-Path $sdk.FullName 'x64/signtool.exe'
}
$out = [IO.Path]::GetFullPath($OutputDirectory)
if ((Test-Path -LiteralPath $out) -and (Get-ChildItem -LiteralPath $out -Force)) { throw 'Use an empty directory for release artifacts.' }
$variables = @{ROLECREW_CERTIFICATE=$pin;ROLECREW_SIGNTOOL=$tool;ROLECREW_TIMESTAMP=$TimestampServer.AbsoluteUri;ROLECREW_UPDATE_FEED=$Feed.AbsoluteUri}
$previous = @{}
try {
    foreach ($name in $variables.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name,$variables[$name])
    }
    $options = @('--config',"$PSScriptRoot/signing/builder-config.cjs")
    & "$PSScriptRoot/package-windows.ps1" -Version $Version -OutputDirectory $out -BuilderArgs $options
    $exe = Join-Path $out "RoleCrew-AI-$Version-x64.exe"
    foreach ($file in @((Get-Item -LiteralPath $exe)) + @(Get-ChildItem -LiteralPath "$out/win-unpacked" -File -Recurse | Where-Object Extension -in '.exe','.dll','.node','.ps1')) {
        & $tool verify /pa /q $file.FullName
        if ($LASTEXITCODE -ne 0) { throw "Unsigned payload: $($file.Name)" }
        if ($file.Name -like 'RoleCrew*' -or $file.Name -eq 'windows-update.ps1') {
            $sig = Get-AuthenticodeSignature -LiteralPath $file.FullName
            if ($sig.Status -ne 'Valid' -or $sig.SignatureType -ne 'Authenticode' -or $sig.SignerCertificate.Thumbprint -ne $pin -or !$sig.TimeStamperCertificate) {
                throw "Publisher or timestamp mismatch: $($file.Name)"
            }
        }
    }
    $receipt = Join-Path $out "RoleCrew-$Version.ps1"
    '# ' + (@{app='RoleCrew AI';version=$Version;commit=$sourceCommit;sha256=(Get-FileHash -LiteralPath $exe).Hash} | ConvertTo-Json -Compress) |
        Set-Content -LiteralPath $receipt -Encoding ascii
    Sign-ReleaseFile $receipt
    $signedRecord = Read-Receipt $receipt $pin
    if ($signedRecord.commit -cne $sourceCommit -or $signedRecord.version -cne $Version -or
        $signedRecord.sha256 -ne (Get-FileHash -LiteralPath $exe).Hash -or !(Get-AuthenticodeSignature -LiteralPath $receipt).TimeStamperCertificate) {
        throw 'Release receipt does not bind the signed installer to the release commit and timestamp.'
    }
    Copy-Item -LiteralPath $receipt -Destination (Join-Path $out 'channel.ps1')
    Write-Host "Signed installer and update receipts ready in $out."
} finally {
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name,$previous[$name]) }
}

