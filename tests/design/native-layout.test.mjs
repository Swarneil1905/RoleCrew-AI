import assert from 'node:assert/strict';
import { test } from 'node:test';
import { sortRuns, todaySpend, allowedMessage, barMessage, messageFor, statusLabel, crewLabel, tone } from '../../src/app/renderer/layouts/native-model.mjs';

const run = (runId, extra) => ({ runId, crewId: 'crew:bug-fix', goal: runId, state: 'running', lastSeq: 1, updatedAt: '2026-12-05T10:00:00Z', ...extra });

test('sorts by each column, flips direction and keeps listed order for ties', () => {
  const runs = [run('b', { spentUsd: '0.5', crewName: 'Docs' }), run('a', { spentUsd: '0.1', crewName: 'Bug fix' }), run('c', { spentUsd: null })];
  assert.deepEqual(sortRuns(runs, 'goal', 'asc').map(r => r.runId), ['a', 'b', 'c']);
  assert.deepEqual(sortRuns(runs, 'goal', 'desc').map(r => r.runId), ['c', 'b', 'a']);
  assert.deepEqual(sortRuns(runs, 'spend', 'desc').map(r => r.runId), ['b', 'a', 'c']);
  assert.deepEqual(sortRuns(runs, 'crew', 'asc').map(r => r.runId), ['a', 'c', 'b']);
  assert.deepEqual(sortRuns(runs, 'status', 'asc').map(r => r.runId), ['b', 'a', 'c']);
  assert.deepEqual(runs.map(r => r.runId), ['b', 'a', 'c'], 'input is not mutated');
});

test('status text and tone follow the run, and a pending approval wins', () => {
  assert.equal(statusLabel(run('x')), 'Working');
  assert.equal(statusLabel(run('x', { state: 'paused' })), 'Paused');
  assert.equal(statusLabel(run('x', { pendingApprovals: 1 })), 'Waiting for you');
  assert.equal(tone(run('x', { pendingApprovals: 1 })), 'waiting');
  assert.equal(tone(run('x', { state: 'failed' })), 'danger');
  assert.equal(crewLabel(run('x')), 'bug-fix');
});

test('today spend adds priced runs updated today and is null when none are priced', () => {
  const now = new Date('2026-12-05T12:00:00Z');
  const runs = [run('a', { spentUsd: '0.84' }), run('b', { spentUsd: '0.74' }), run('c', { spentUsd: '9', updatedAt: '2026-12-01T10:00:00Z' }), run('d')];
  assert.equal(todaySpend(runs, now), '$1.58');
  assert.equal(todaySpend([run('d')], now), null);
});

test('the message bar names the agent for an approval and shows errors for failed runs', () => {
  const waiting = run('w', { state: 'awaiting_approval', pendingApprovals: 1, agents: [{ agentId: 'lead', name: 'Lead' }] });
  const ask = (kind, extra) => messageFor(waiting, { agentId: 'lead', kind, detail: 'The first write in this run.', ...extra });
  assert.deepEqual(ask('write', { files: ['Sales.cs', 'SalesChecks.cs'] }),
    { kind: 'approval', who: 'Lead', title: 'Lead wants to write 2 files.', detail: 'Sales.cs and SalesChecks.cs' });
  assert.deepEqual([ask('write', { files: ['a', 'b', 'c'] }).detail, ask('write', { files: ['a'] }).title], ['a, b and c', 'Lead wants to write 1 file.']);
  assert.deepEqual(ask('command', { detail: 'npm test', files: null }), { kind: 'approval', who: 'Lead', title: 'Lead wants to run a command.', detail: 'npm test' });
  assert.deepEqual(['write', 'spawn', 'budget', 'every_step', 'ask_human'].map(kind => ask(kind).title), ['Lead wants to write files.',
    'Lead wants to start a subagent.', 'Lead wants to go past the budget.', 'Lead wants to take the next step.', 'Lead has a question for you.']);
  assert.equal(messageFor(waiting, { agentId: 'lead', detail: 'Send the packet' }).title, 'Lead is waiting for you');
  assert.deepEqual(allowedMessage('Lead'), { kind: 'done', title: 'Allowed.', detail: 'Lead has your approval.' });
  assert.equal(ask('command', { detail: 'rm -rf build', files: ['build'] }).detail, 'rm -rf build', 'a command is never replaced by its files');
  const open = ask('write', { files: ['a'] }), allowed = { approvalId: 'one', who: 'Lead' };
  assert.equal(barMessage(open, { approvalId: 'one' }, null).kind, 'approval');
  assert.equal(barMessage(open, { approvalId: 'one' }, allowed).kind, 'done', 'the answered approval, still listed');
  assert.equal(barMessage(null, null, allowed).kind, 'done', 'nothing left to answer');
  assert.equal(barMessage(open, { approvalId: 'two' }, allowed).kind, 'approval', 'a new approval wins');
  assert.equal(barMessage(open, null, allowed).kind, 'approval', 'an approval that has not loaded is not hidden');
  assert.equal(barMessage({ kind: 'error' }, null, allowed).kind, 'error');
  assert.equal(barMessage(null, null, null), null, 'dismissed');
  assert.equal(messageFor(run('ok'), null), null);
  assert.equal(messageFor(run('f', { state: 'failed' }), null).kind, 'error');
});
