Closes #

## Evidence
- [ ] Every box in the issue is checked below with its evidence.
- [ ] `pwsh -File scripts/ci.ps1` is green.

## Screens
For every screen this PR touches, paste its `app | target` image from `artifacts/screens/compare/` (run `npm run test:screens --prefix src/app -- --compare --set v0.3`, or download the `screen-compare` artifact from CI). List each difference as fixed, kept on purpose (with the reason) or moved to a new issue.

| Screen | Compare image | Differences |
| --- | --- | --- |
|  |  |  |

## Words
- [ ] New or changed user-facing strings pass a humanizer or unslop pass and `docs/design/copy-guide.md`.
