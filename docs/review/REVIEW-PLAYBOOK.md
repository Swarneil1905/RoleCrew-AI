# Review playbook (Codex review session)

How a fresh Codex session reviews a PR written by another Codex session. Goal: catch what breaks the issue, the design or the security model before the owner merges. One PR per review session, and never review in the session that wrote the code.

## 1. Start

Open a new Codex session (not the one that built the PR) and use:

```
You are the reviewer, not the author. Review PR #<n> for issue #<m>.
Follow docs/review/REVIEW-PLAYBOOK.md. Do not edit files or push.
Give me the report in the format in section 3.
```

Codex's built-in review command can be used for the first pass over the diff, but the checklists below are still required.

Then:
1. `gh pr view <n>` and `gh pr diff <n>`; `gh issue view <m>`.
2. Read the acceptance criteria. List them; each becomes a pass/fail line in the report.
3. Identify the area and read only the matching design sections:
   - UI: `docs/design/UI-UX-SPEC.md` sections 2, 3, 4 and the screen in 5, plus the mockup the issue names in `docs/design/mockups/`.
   - Core, protocol, processes: the ADRs in `docs/adr/` that cover the area.
   - Security-sensitive areas (Host, Vault, Runtimes, Workspaces, CrewMcp, McpShim, Policy, EventStore, Electron main or preload): `docs/security/windows-beta.md` and the security checklist below.
4. Check out the branch and run builds and tests quietly. Report only failures.

## 2. Checklists

### Correctness
- [ ] Every acceptance criterion is met and covered by a test.
- [ ] State changes go through events; no hidden mutable state that the UI depends on.
- [ ] Error paths return the documented codes and messages.
- [ ] Cancellation and timeouts are honored.

### Architecture
- [ ] No forbidden references (Domain purity, renderer imports, runtime coupling).
- [ ] Generated files untouched; schema changed and regenerated if the protocol changed.
- [ ] Names match the vocabulary in `PRODUCT-SPEC.md` section 4.
- [ ] No code changes in `legacy/`.

### Security
- [ ] No secret, prompt or file content reaches an event, log, exception message, argv or child environment.
- [ ] The renderer gains no capability beyond the generated protocol client.
- [ ] No process start uses a shell string or `UseShellExecute = true`.
- [ ] File operations for an agent canonicalize paths and stay inside its worktree.
- [ ] Model or tool output cannot trigger an action without a policy decision or the owner's approval.
- [ ] Every outbound call has a dispatch preview and a budget reservation first.
- [ ] No code updates or deletes event rows.
- [ ] New dependencies are needed, maintained, permissively licensed and locked.

### Tests
- [ ] Tests were written for the behavior, including failure cases.
- [ ] Golden transcripts updated only when behavior intentionally changed, and the PR explains why.
- [ ] No network, real clock or random ids in non-live tests.

### UI (if touched)
- [ ] Tokens and components only; no raw colors or off-scale spacing.
- [ ] Empty, loading, error and filled states.
- [ ] Keyboard path and accessible names.
- [ ] Copy follows `UI-UX-SPEC.md` section 6.
- [ ] Fixture-harness screenshots attached at 1280x800 and 1920x1080 for each affected layout.
- [ ] The screen matches the structure of the mockup the issue names (regions, hierarchy, what is visible without scrolling). A PR that meets its criteria but not the mockup's structure is blocking.

### Hygiene
- [ ] PR says `Closes #<m>`; scope matches the issue.
- [ ] No TODO without an issue link; no commented-out code; no debug logging left.
- [ ] New dependencies justified and locked.

## 3. Report format

```
PR #<n> review for issue #<m>: <APPROVE | CHANGES REQUESTED>

Acceptance criteria
- [x] <criterion> (test: <name>)
- [ ] <criterion>: <what is missing>

Blocking
1. <file>:<line> <what is wrong>. <why it matters>. <suggested fix>.

Should fix
1. ...

Nits
1. ...

Build and tests: <pass | failures listed>
```

Blocking means: an acceptance criterion is unmet, a hard rule in `AGENTS.md` is broken, a security check fails, or tests fail. Everything else is should-fix or a nit. Do not block on style the formatter handles.

## 4. Posting

When the owner asks, post the report as a PR review (`gh pr review <n> --comment --body-file <file>` or `--request-changes`). Do not approve on GitHub; the owner approves by merging. Do not push commits to the PR branch unless the owner asks.
