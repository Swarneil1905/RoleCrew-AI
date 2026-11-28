# Dispatch policy

`DispatchPolicy.Prepare` persists the exact text packet, agent, provider, endpoint,
model, output cap, prices and both budgets. Its returned consent scope binds all
those values and the unique preview ID. `preview.get` exposes the packet as well
as its hash, estimated input/output tokens and nullable estimated USD. New preview
events include `packet`, `endpoint` and `consentScope`; these fields remain optional
in the wire schema so existing stored events can still replay.

Starting a run must create a preview and wait for owner approval. The engine calls
`Authorize(previewId, consentScope)` immediately before sending, and sends only
the returned stored packet. Approval of a different scope, missing consent,
unknown prices and replayed approvals fail without dispatch. The runtime must use
a fresh session and the preview's exact output cap; hidden conversation history
would invalidate the estimate and consent. Unknown price is never zero. A known
zero price is allowed, for example for an explicitly configured local model.

Each authorization atomically reserves the conservative input token bound plus
maximum output against both run and crew USD/token limits. UTF-8 bytes plus 64
framing tokens conservatively bound plain text input. SQLite immediate transactions
serialize concurrent authorizations even through separate store instances. Limits
are pinned on the first reservation and cannot be raised by another run. Paid
dispatch needs explicit known prices; callers must supply approved, current rates.

Settlement records final actual usage once. A missing receipt keeps the complete
reservation, including after cancellation or process restart. Reservations never
expire automatically: spending might have occurred before a crash. An outstanding
reservation can therefore exhaust a scope until a trusted receipt is reconciled.
Provider-side billing or a provider that ignores its output cap cannot be stopped
retroactively; the adapter cap and conservative reservation are the preflight
bound. No provider calls occur in the policy tests.

The executable `tests/RoleCrew.Tests.Policy` suite covers direct authorization
bypass attempts, exact consent, unknown price, per-run and crew concurrency,
settlement, limit changes, explicit zero pricing and restart retention. Windows CI
builds and runs it.

## Autonomy levels

Each run records its crew's `autonomy` on `run.created` (`watch-only`,
`approve-key-steps`, `approve-everything`; absent means `approve-key-steps`).
Dispatch consent above is unchanged at every level. The level only decides which
runtime permission requests stop for the owner (`AutonomyGate`). Watch only asks
for none. Approve key steps asks for the run's first write, spawning agents,
shell commands and the spend that crosses 50% of a budget. Approve everything
asks for every request. A request the level answers is still journaled as a
decided approval with a note naming the level, and an approved write still
records its write-intent fence.

Limits of the key-step triggers:

- First write means no approved Write-kind request earlier in the run. An approved
  command or spawn does not count, even though it also records write intent.
- Runs do not track spend while they execute, and runtime permission requests carry
  no budget figures. Only the `AutonomyGate.CrossesHalf` predicate and a runtime
  Budget request are covered. Under approve key steps every Budget request asks
  the owner. The engine does not detect the 50% crossing by itself yet.
- ACP kinds `edit`, `delete` and `move` ask as writes. `read`, `search` and `think`
  map to EveryStep and are answered automatically at approve key steps and watch
  only. Every other kind (`execute`, `fetch`, `switch_mode`, `other`, missing or
  unknown) asks as a command, so it stops at approve key steps.
- Automatic answers are journaled with a system actor and the note
  "Approved by the crew's autonomy level (...)".
