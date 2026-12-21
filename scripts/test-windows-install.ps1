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
$coreStart = [Diagnostics.ProcessStartInfo]::new((Join-Path $coreDir 'RoleCrew.Core.exe'))
$coreStart.UseShellExecute = $false
$coreStart.CreateNoWindow = $true
$coreStart.RedirectStandardInput = $true
$coreStart.ArgumentList.Add('--fixture')
$coreStart.ArgumentList.Add('bug-fix-waiting')
$coreProbe = [Diagnostics.Process]::Start($coreStart)
try {
    $coreProbe.StandardInput.Close()
    if (!$coreProbe.WaitForExit(10000) -or $coreProbe.ExitCode -ne 64) {
        throw 'Packaged core contains the developer fixture entry point.'
    }
} finally {
    if (!$coreProbe.HasExited) { $coreProbe.Kill($true); $coreProbe.WaitForExit() }
    $coreProbe.Dispose()
}
$start.ArgumentList.Add('--fixture=bug-fix-waiting')
$fixtureProbe = [Diagnostics.Process]::Start($start)
try {
    if (!$fixtureProbe.WaitForExit(15000) -or $fixtureProbe.ExitCode -ne 64) {
        throw 'Packaged desktop accepted the developer fixture switch.'
    }
} finally {
    if (!$fixtureProbe.HasExited) { $fixtureProbe.Kill($true); $fixtureProbe.WaitForExit() }
    $fixtureProbe.Dispose()
}
$null = $start.ArgumentList.Remove('--fixture=bug-fix-waiting')
$appProcess = [Diagnostics.Process]::Start($start)
try {
    $deadline = [DateTime]::UtcNow.AddSeconds(90)
    do {
        Start-Sleep -Milliseconds 500
        $appProcess.Refresh()
        if ($appProcess.HasExited) { throw "Desktop exited $($appProcess.ExitCode) before connecting." }
        if ($appProcess.MainWindowHandle -eq [IntPtr]::Zero) { continue }
        $window = [Windows.Automation.AutomationElement]::FromHandle($appProcess.MainWindowHandle)
        # A crew card's name carries its summary after the crew name.
        $preset = $window.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition) |
            Where-Object { $_.Current.Name -like 'Analyst debate*' } | Select-Object -First 1
        if (-not $preset) {
            # A first launch asks for a layout before the Workbench loads.
            $skipName = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, 'Skip')
            $skip = $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $skipName)
            if ($skip) { $skip.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
            # Home's View all reveals the sidebar. Both actions are ordinary buttons that support Invoke.
            foreach ($label in 'New run', 'View all') {
                $name = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $label)
                $button = $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $name)
                if ($button) {
                    $invoke = $null
                    if ($button.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$invoke)) { $invoke.Invoke() }
                    break
                }
            }
        }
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
