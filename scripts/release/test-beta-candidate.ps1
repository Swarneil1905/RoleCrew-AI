[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^v\d+\.\d+\.\d+-beta\.\d+$')][string]$Tag,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{40}$')][string]$Commit,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{40}$')][string]$PublisherThumbprint,
    [Parameter(Mandatory)][string]$Directory
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../../src/app/update/windows-update.ps1"
$version = $Tag.Substring(1)
$installer = Join-Path $Directory "RoleCrew-AI-$version-x64.exe"
$receipt = Join-Path $Directory "RoleCrew-$version.ps1"
$pin = $PublisherThumbprint.ToUpperInvariant()
foreach ($file in @($installer,$receipt)) {
    Assert-Publisher $file $pin
    $signature = Get-AuthenticodeSignature -LiteralPath $file
    if (!$signature.TimeStamperCertificate -or $signature.SignerCertificate.Subject -eq $signature.SignerCertificate.Issuer) {
        throw 'A timestamped, CA-issued publisher signature is required.'
    }
}
$record = Read-Receipt $receipt $pin
if ($record.version -cne $version -or $record.commit -cne $Commit -or $record.sha256 -ne (Get-FileHash -LiteralPath $installer).Hash) {
    throw 'The signed receipt does not identify this installer, version and source commit.'
}
& "$PSScriptRoot/../test-windows-install.ps1" -Installer $installer
