# Build the Windows installer

On Windows x64, use PowerShell 7, .NET SDK 10 and Node 22:

```powershell
./scripts/package-windows.ps1 -Version 0.1.0-beta.1
```

The script builds the React renderer and preload, publishes the self-contained core with partial trimming, and packages both in a per-user NSIS installer. Stock crew templates, the app icon and the native job-object module ship with it. The installer is under `artifacts/windows-installer/`. Building locally never publishes a release.

Use a fresh Windows user or VM for the install smoke test:

```powershell
./scripts/test-windows-install.ps1 -Installer (Get-Item artifacts/windows-installer/RoleCrew-AI-*-x64.exe).FullName
```

The test installs the app, starts it with a disposable profile, waits for the built-in crew to appear, checks which core executable and CLR the desktop loaded, and runs the uninstaller. The Windows package workflow moves the installer to a separate hosted VM for this test. Node, a .NET SDK and a machine-wide .NET runtime are unnecessary on the target machine. Model-dependent runs still need their chosen provider.
