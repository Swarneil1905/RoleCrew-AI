# Windows beta release checklist

A pull request prepares the release. Record the release URL and signed install job before moving #57 to Done. The owner controls the merge and the publication.

## Prepare the candidate

1. Squash the release PRs in the verified order. Record the full `main` commit SHA and a prerelease version such as `0.2.0-beta.1`. Wait for the Windows CI, Windows package, Signed update checks and User guide workflows on that commit.
2. On a fresh Windows account, follow the README once using an installed local Ollama model. Confirm the three roles dispatch, approvals work, the Editor’s claim opens the recorded source excerpt, and the branded app also starts after reopening. Record whether each check used a real model or fixtures. The template CI covers all three crews with fake agents. Record unresolved security findings and their disposition before choosing to ship.
   Then install the candidate and run `pwsh -File scripts/smoke-real-run.ps1` on it. It runs Single agent and Bug fix on a seeded repository with the smallest installed Ollama model that can use tools. Attach `smoke-result.txt` and both transcripts to the release PR. A FAIL row blocks the release.
3. On the protected signing machine, check out that exact commit in a clean working directory. Run the [Windows signing procedure](windows-signing.md) with the real publisher certificate and owner-approved update feed. Withhold publication if the signing identity or feed is unavailable. Run the update/rollback rehearsal from the signing guide. Stage the immutable versioned update files on the approved feed before promoting its channel.
4. Under GitHub repository Actions variables, set `ROLECREW_SIGNER_THUMBPRINT` to the public leaf-certificate thumbprint used by the release signer. Keep the private key on the signing machine.
5. Create a draft with an unused tag, marked as a prerelease, explicitly targeting the full SHA. Attach exactly the signed installer and the signed versioned receipt generated together by the signing script. Add release notes describing features, limitations and known issues; attach the product video separately after the beta has shipped.

   ```powershell
   $version = '0.2.0-beta.1'
   $commit = git rev-parse HEAD
   gh release create "v$version" "RoleCrew-AI-$version-x64.exe" "RoleCrew-$version.ps1" --target $commit --draft --prerelease --title "RoleCrew AI $version" --notes-file beta-notes.md
   ```

   Supply the actual local paths for both signed artifacts and the release notes. The draft step leaves the tag uncreated until the release is published. The gate rejects a tag that already exists.

## Verify and publish

Run **Actions → Publish Windows beta → Run workflow** on `main`, using the draft tag. This is the owner’s publication action. The workflow:

- Confirms the draft targets the current main SHA and checks the CI, installer, signed-update and guide runs for that SHA. Downloads the two named assets by ID and verifies their SHA-256 digests.
- Starts a separate Windows runner with a read-only repository token. It validates both embedded, timestamped Authenticode signatures against the configured publisher and checks the signed receipt against the source commit, version and installer hash.
- Silently installs those exact bytes in a fresh profile, opens Workbench, checks that the core loaded its bundled runtime and the crew catalog, then uninstalls. The hosted machine has developer tools; the app runs with an empty .NET root and restricted PATH, and the check measures the actual loaded CLR.
- Rechecks the current main SHA, draft and asset identities, then publishes the same draft as a prerelease. An advanced branch, changed asset, wrong signer or failed test stops publication.

Store the publisher thumbprint, source SHA, package digest, clean-install job and published release URL with the release evidence. Promote the update channel only after the feed's immutable files are verified. Run the installed beta once against the published channel. Complete #57 after the install evidence and public or repository-visible prerelease URL are confirmed.
