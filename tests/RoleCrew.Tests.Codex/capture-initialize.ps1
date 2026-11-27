param([Parameter(Mandatory)][string] $CodexExecutable)
$ErrorActionPreference = 'Stop'
$start = [System.Diagnostics.ProcessStartInfo]::new($CodexExecutable)
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardInput = $true
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$start.StandardInputEncoding = [System.Text.UTF8Encoding]::new($false)
$start.ArgumentList.Add('app-server')
$start.ArgumentList.Add('--listen')
$start.ArgumentList.Add('stdio://')
$child = [System.Diagnostics.Process]::Start($start)
try {
    $errors = $child.StandardError.ReadToEndAsync()
    $request = '{"id":1,"method":"initialize","params":{"clientInfo":{"name":"rolecrew","title":"RoleCrew AI","version":"0.1.0"}}}'
    $child.StandardInput.WriteLine($request)
    $child.StandardInput.Flush()
    $reply = $child.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(30)).GetAwaiter().GetResult()
    if (($reply | ConvertFrom-Json).id -ne 1) { throw 'Unexpected initialization reply.' }
    $redacted = $reply | ConvertFrom-Json
    $redacted.result.codexHome = '<CODEX_HOME>'
    $reply = $redacted | ConvertTo-Json -Depth 10 -Compress
    $initialized = '{"method":"initialized","params":{}}'
    $child.StandardInput.WriteLine($initialized)
    $child.StandardInput.Flush()
    New-Item -ItemType Directory -Force -Path "$PSScriptRoot/fixtures" | Out-Null
    @($request, $reply, $initialized) | Set-Content -Encoding utf8 "$PSScriptRoot/fixtures/initialize.ndjson"
}
finally {
    if (-not $child.HasExited) { $child.Kill($true) }
    $child.WaitForExit()
    $child.Dispose()
}
