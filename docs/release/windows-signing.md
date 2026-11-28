# Sign and update the Windows beta

A public Windows code-signing certificate identifies the publisher on the installer. The signer needs the private key. Testers need only the installer. Windows Defender SmartScreen may still show a reputation warning for a new release.

## First release

1. Obtain an Authenticode code-signing certificate from a publicly trusted certificate authority. Complete its identity check. For this packaging script, use a provider offering a hardware token or managed key exposed through the Windows certificate store and a Windows key storage provider. Install the provider on a protected Windows signing machine. Keep the private key there. Microsoft documents the [signing tools](https://learn.microsoft.com/en-us/windows/win32/seccrypto/signtool) and [Windows certificate-store signing](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.security/set-authenticodesignature).
2. Install the Windows SDK signing tools, PowerShell 7, Node and .NET required by the build. In the signing account run `Get-ChildItem Cert:/CurrentUser/My -CodeSigningCert | Select-Object Subject,Thumbprint,NotAfter`. The thumbprint identifies the certificate and is safe to share. If the list is empty, finish the certificate setup before publishing.
3. Pick an HTTPS directory that testers can read anonymously. The update client sends no GitHub token. A private GitHub Release can serve invited testers the initial download, but the updater needs a readable feed. Use a separate public download host or public release-assets repository with a stable feed directory.
4. On the reviewed release commit, run the following from the repository root. Supply the actual thumbprint and feed. Choose a new output directory.

```powershell
./scripts/sign-windows-release.ps1 -Version 0.1.0-beta.1 `
    -CertificateThumbprint <40-hex-thumbprint> `
    -Feed https://downloads.example.org/rolecrew/ `
    -OutputDirectory ./artifacts/signed-beta-1
```

The command signs the app, core binaries, update worker and installer with SHA-256 and a timestamp. It keeps third-party binaries that already have valid embedded signatures. It verifies the resulting payload and refuses to create release receipts on a verification failure.

5. On a clean Windows runner with the stock trust store, verify the downloaded installer with `Get-AuthenticodeSignature`, compare the signer thumbprint, and run the install smoke check from #51. Publish the versioned installer and signed receipt to the feed, then publish the identical `channel.ps1` last. Receipts contain a version and SHA-256 digest on a signed comment line. The updater reads the data without executing the receipt. Keep previous versioned installers and receipts available for rollback. Never replace the bytes at a versioned URL.
6. Upload the signed installer and versioned receipt to the GitHub prerelease. Record its version, commit and SHA-256. The CI signing fixture is disposable and cannot serve as the production identity.

## What happens during an update

A signed installation checks its configured feed after a normal exit. The worker downloads a newer version and the installer for the current version before changing the app. It verifies trusted Authenticode signatures against the pinned publisher certificate and checks both installers against their signed digests. A reopened Workbench postpones installation. The per-user upgrade leaves the owner's profile in place.

The worker starts the new Workbench with an empty temporary profile. The probe succeeds after its renderer connects to the core and confirms the expected app version. A failed launch reinstalls the previous signed build and probes it. The failed version is skipped on future checks. Before installing, the worker registers a signed recovery copy outside the app directory with Windows RunOnce for the current account. If Windows stops during installation, the next sign-in restores the previous signed build using its cached receipt. A completed update clears that registration. If rollback also fails, the cached installers and recovery journal remain in `%LOCALAPPDATA%\RoleCrew AI\Updates`. The owner can reinstall the verified prior installer from that folder.

The beta accepts `major.minor.patch-beta.N` and stable `major.minor.patch`. A certificate change requires the owner to distribute a newly signed installer directly; clients keep trusting the original pinned certificate until that handoff. Production testing should include a real signed upgrade from one public beta to the next.

## CI evidence

The `Windows signed updates` job creates an ephemeral code-signing identity on a GitHub-hosted runner. It checks tampered receipts and other signer pins, launches signed PE fixtures, restores the prior version after a failed startup and retains a successful new version. These checks exercise the update protocol. Public-trust signing and publication require the production identity and approved release artifacts.

