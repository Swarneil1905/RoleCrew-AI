# RoleCrew AI: Claude Code

Claude Code is the build agent for this repo. The owner (Swarneil) merges every PR. Follow `AGENTS.md`: it holds the roles, hard rules, definition of done and pointers to every design document. This file only adds what is specific to Claude Code.

## Before any UI change

1. Read the issue. It names a target screen in `docs/design/mockups/v0.3/` (older issues: `archive/v0.2/`). Open the `.png` and the `.html`; the screen is the acceptance target, not a suggestion. v0.3 screens must match exactly; the pixel gate in that folder's README checks it.
2. Read `docs/design/ANTI-SLOP.md`. A PR that repeats one of its patterns is sent back.
3. Read the section of `docs/design/UI-UX-SPEC.md` the issue names, plus `docs/design/copy-guide.md`.

## Working an issue

- One issue per session, one branch (`claude/issue-<N>-<short-name>`), one PR. Run `/clear` between issues.
- Tests first. Then the smallest change that passes. Run `/ponytail` for the session if the plugin is installed.
- Before the PR, run humanizer or unslop over every user-facing string you added or changed, and over the PR description. Do not run them on code.
- Screenshot the screen in fixture mode at 1440 x 900 and put it beside the target mockup in the PR. List every difference as fixed, kept on purpose (with the reason) or moved to a new issue.
- Run the code-reviewer subagent on the diff against the issue, the mockup and `ANTI-SLOP.md`. Fix what it finds.
- Never push to `main`, release, or change CI secrets unless the owner asks.

## Skills to install once (owner, in Claude Code)

```text
/plugin marketplace add DietrichGebert/ponytail
/plugin install ponytail@ponytail
/plugin marketplace add MohamedAbdallah-14/unslop
/plugin install unslop
```

Humanizer is a plain skill folder. In PowerShell:

```powershell
git clone https://github.com/blader/humanizer.git "$env:USERPROFILE\.claude\skills\humanizer"
```

Restart Claude Code after installing. If a command fails, use the manual install in that project's README. They are third-party; read each SKILL.md before enabling it.

## Token budget (Claude Pro)

- Opus for planning; Sonnet for implementation and tests.
- Quiet builds and tests that print only failures.
- Search or read a line range instead of whole large files.
