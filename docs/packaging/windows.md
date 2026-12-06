# Build the Windows installer

On Windows x64, use PowerShell 7, .NET SDK 10 and Node 22:

```powershell
./scripts/package-windows.ps1 -Version 0.2.0-beta.1
```

The script builds the React renderer and preload, publishes the self-contained core with partial trimming, and packages both in a per-user NSIS installer. Stock crew templates, the app icon and the native job-object module ship with it. The installer is under `artifacts/windows-installer/`. Building locally never publishes a release.

Use a fresh Windows user or VM for the install smoke test:

```powershell
./scripts/test-windows-install.ps1 -Installer (Get-Item artifacts/windows-installer/RoleCrew-AI-*-x64.exe).FullName
```

The test installs the app, starts it with a disposable profile, waits for the built-in crew to appear, checks which core executable and CLR the desktop loaded, and runs the uninstaller. The Windows package workflow moves the installer to a separate hosted VM for this test. Node, a .NET SDK and a machine-wide .NET runtime are unnecessary on the target machine. Model-dependent runs still need their chosen provider.

## Publish to GitHub Releases

The Release Windows workflow (`.github/workflows/release-windows.yml`) runs on a stable `v*` tag such as `v0.2.0`, or by hand from that tag with Run workflow. Beta tags (`v*-beta.N`) belong to the signed beta flow and do not trigger it. The workflow calls the Windows package workflow with the tag's version, so it builds `RoleCrew-AI-0.2.0-x64.exe` and runs the install smoke test on a separate clean runner. Only then does it create a **draft** release with the installer, a `.sha256` file and the notes from `docs/release/`. Nothing is public until the owner publishes the draft.

**The installer from this workflow is unsigned.** Windows SmartScreen warns that the publisher is unknown until the owner signs it (see `docs/release/windows-signing.md`). The release body says so.

To publish: tag the reviewed `main` commit (`git tag v0.2.0 <sha>`, `git push origin v0.2.0`), wait for Release Windows to pass, open the draft under Releases, check the files, and press Publish release.

