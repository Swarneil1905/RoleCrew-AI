[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Install')] [string] $Installer,
    [Parameter(Mandatory, ParameterSetName = 'Unpacked')] [string] $AppDirectory
)

$ErrorActionPreference = 'Stop'
$sandbox = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "rolecrew-install-$([guid]::NewGuid().ToString('N'))")
if ($PSCmdlet.ParameterSetName -eq 'Install') {
    # Run on a fresh Windows user/VM. NSIS registers the per-user uninstaller.
    $AppDirectory = Join-Path $sandbox.FullName 'RoleCrew'
    $setup = Start-Process -FilePath (Resolve-Path $Installer) -ArgumentList "/S /D=$AppDirectory" -Wait -PassThru -WindowStyle Hidden
    if ($setup.ExitCode -ne 0) { throw "Setup exited $($setup.ExitCode)." }
}
$appPath = (Resolve-Path (Join-Path $AppDirectory 'RoleCrew AI.exe')).Path
$coreDir = (Resolve-Path (Join-Path $AppDirectory 'resources/core')).Path
Add-Type -AssemblyName UIAutomationClient
$profile = Join-Path $sandbox.FullName 'profile'
$start = [Diagnostics.ProcessStartInfo]::new($appPath)
$start.UseShellExecute = $false
$start.WorkingDirectory = $sandbox.FullName
$start.ArgumentList.Add("--user-data-dir=$profile")
$start.ArgumentList.Add('--force-renderer-accessibility')
$start.ArgumentList.Add('--disable-gpu')
# The desktop child sees only Windows system tools and an empty .NET root. Verify
# the actual loaded CLR path too; installed global runtimes cannot satisfy this check.
$start.Environment['PATH'] = "$env:WINDIR/System32;$env:WINDIR"
$start.Environment['DOTNET_ROOT'] = Join-Path $sandbox.FullName 'empty-dotnet'
$start.Environment['DOTNET_ROOT_X64'] = $start.Environment['DOTNET_ROOT']
$appProcess = [Diagnostics.Process]::Start($start)
try {
    $deadline = [DateTime]::UtcNow.AddSeconds(90)
    do {
        Start-Sleep -Milliseconds 500
        $appProcess.Refresh()
        if ($appProcess.HasExited) { throw "Desktop exited $($appProcess.ExitCode) before connecting." }
        if ($appProcess.MainWindowHandle -eq [IntPtr]::Zero) { continue }
        $window = [Windows.Automation.AutomationElement]::FromHandle($appProcess.MainWindowHandle)
        $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, 'Analyst debate')
        $preset = $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
        if ($preset) { break }
    } while ([DateTime]::UtcNow -lt $deadline)
    if (-not $preset) { throw 'Installed Workbench did not load its crew catalog from the bundled core.' }
    $child = Get-CimInstance Win32_Process -Filter "ParentProcessId = $($appProcess.Id) AND Name = 'RoleCrew.Core.exe'"
    if (@($child).Count -ne 1 -or $child.ExecutablePath -ne (Join-Path $coreDir 'RoleCrew.Core.exe')) {
        throw 'The installed desktop did not start its bundled core.'
    }
    $clr = (Get-Process -Id $child.ProcessId).Modules | Where-Object ModuleName -eq 'coreclr.dll'
    if ($clr.FileName -ne (Join-Path $coreDir 'coreclr.dll')) { throw 'The core did not load its bundled .NET runtime.' }
    Write-Host 'Verified installed Workbench, crew catalog, and app-local .NET runtime.'
} finally {
    $appProcess.Refresh()
    if (-not $appProcess.HasExited) {
        $null = $appProcess.CloseMainWindow()
        if (-not $appProcess.WaitForExit(10000)) { $appProcess.Kill($true); $appProcess.WaitForExit() }
    }
}
if ($PSCmdlet.ParameterSetName -eq 'Install') {
    $uninstaller = Get-Item -LiteralPath (Join-Path $AppDirectory 'Uninstall RoleCrew AI.exe')
    $uninstall = Start-Process -FilePath $uninstaller.FullName -ArgumentList '/S' -Wait -PassThru -WindowStyle Hidden
    if ($uninstall.ExitCode -ne 0) { throw "Uninstall exited $($uninstall.ExitCode)." }
}
