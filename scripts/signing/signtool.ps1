function Sign-ReleaseFile([string]$file) {
    & $env:ROLECREW_SIGNTOOL sign /q /fd SHA256 /sha1 $env:ROLECREW_CERTIFICATE /tr $env:ROLECREW_TIMESTAMP /td SHA256 $file
    if ($LASTEXITCODE -ne 0) { throw "Authenticode signing failed for $file." }
    $sig = Get-AuthenticodeSignature -LiteralPath $file
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Thumbprint -ne $env:ROLECREW_CERTIFICATE -or !$sig.TimeStamperCertificate) {
        throw "Expected timestamped publisher signature for $file."
    }
}

