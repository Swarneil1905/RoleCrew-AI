import assert from 'node:assert/strict';
import { test } from 'node:test';
import { sortRuns, todaySpend, messageFor, statusLabel, crewLabel, tone } from '../../src/app/renderer/layouts/native-model.mjs';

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
  assert.deepEqual(messageFor(waiting, { agentId: 'lead', detail: 'write 2 files' }),
    { kind: 'approval', title: 'Lead is waiting for you', detail: 'write 2 files' });
  assert.equal(messageFor(run('ok'), null), null);
  assert.equal(messageFor(run('f', { state: 'failed' }), null).kind, 'error');
});
