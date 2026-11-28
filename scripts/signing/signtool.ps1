function Sign-ReleaseFile([string]$file) {
    & $env:ROLECREW_SIGNTOOL sign /q /fd SHA256 /sha1 $env:ROLECREW_CERTIFICATE /tr $env:ROLECREW_TIMESTAMP /td SHA256 $file
    if ($LASTEXITCODE -ne 0) { throw "Authenticode signing failed for $file." }
    # Get-AuthenticodeSignature prefers a matching system catalog even when
    # the file also carries the embedded publisher signature just written.
    & $env:ROLECREW_SIGNTOOL verify /pa /q /tw $file
    if ($LASTEXITCODE -ne 0) { throw "Expected a trusted, timestamped embedded signature for $file." }
}

function Protect-PayloadBinary([IO.FileInfo]$file) {
    $stream = $file.OpenRead()
    try {
        $pe = [Reflection.PortableExecutable.PEReader]::new($stream)
        $table = $pe.PEHeaders.PEHeader.CertificateTableDirectory
        $hasSignature = $table.Size -ne 0 -or $table.RelativeVirtualAddress -ne 0
    } finally { $stream.Dispose() }
    if ($hasSignature) {
        & $env:ROLECREW_SIGNTOOL verify /pa /q $file.FullName
        if ($LASTEXITCODE -ne 0) { throw "Invalid existing embedded signature: $($file.Name)" }
        if ($file.Name -notlike 'RoleCrew.*') { return }
    }
    Sign-ReleaseFile $file.FullName
}

