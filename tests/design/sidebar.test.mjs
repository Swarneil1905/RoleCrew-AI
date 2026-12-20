import { test } from 'node:test';
import assert from 'node:assert/strict';
import { agentState, groupId, groupRuns, runMeta, runMenuItems, waitingNote } from '../../src/app/renderer/sidebar-model.mjs';

const now = new Date('2026-12-03T15:00:00');
const at = text => new Date(text).toISOString();
const run = (runId, state, updatedAt, extra = {}) => ({ runId, goal: runId, state, updatedAt: at(updatedAt), pendingApprovals: 0, spentUsd: null, ...extra });

test('runs group by what needs attention, hide empty groups and keep the newest first', () => {
  const runs = [
    run('older-done', 'completed', '2026-12-02T23:59:00'), run('waiting', 'awaiting_approval', '2026-12-03T14:54:00'),
    run('running', 'running', '2026-12-03T14:58:00'), run('planned', 'planned', '2026-12-03T14:59:00'),
    run('done-today', 'completed', '2026-12-03T00:01:00'), run('stopped', 'cancelled', '2026-12-03T10:00:00'),
    run('asks', 'running', '2026-12-03T14:00:00', { pendingApprovals: 1 }), run('reconcile', 'needs_reconciliation', '2026-12-01T09:00:00')
  ];
  const groups = groupRuns(runs, now);
  assert.deepEqual(groups.map(group => [group.name, group.runs.map(item => item.runId)]), [
    ['Needs you', ['waiting', 'asks', 'reconcile']], ['Running', ['planned', 'running']],
    ['Stopped or failed', ['stopped']], ['Ended', ['done-today', 'older-done']]
  ]);
  assert.deepEqual(groupRuns([], now), []);
});

test('a run moves between groups when its recorded state changes', () => {
  const item = run('one', 'running', '2026-12-03T14:00:00');
  assert.equal(groupRuns([item], now)[0].name, 'Running');
  assert.equal(groupRuns([{ ...item, state: 'awaiting_approval' }], now)[0].name, 'Needs you');
  assert.equal(groupRuns([{ ...item, state: 'paused' }], now)[0].name, 'Running');
  assert.equal(groupRuns([{ ...item, state: 'completed', endReason: 'accepted' }], now)[0].name, 'Done');
});

// QA-08: the group comes from how the run ended, not from the day it ended. Only an accepted run is Done.
test('each end reason lands in one group', () => {
  const ended = reason => groupRuns([run('r', reason === 'failed' ? 'failed' : 'completed', '2026-11-26T10:00:00', { endReason: reason })], now)[0].name;
  assert.equal(ended('accepted'), 'Done');
  assert.equal(ended('crew_finished'), 'Needs you');
  for (const reason of ['owner_stopped', 'round_limit', 'budget', 'stalled', 'failed']) assert.equal(ended(reason), 'Stopped or failed', reason);
  assert.equal(groupRuns([run('old', 'completed', '2026-11-26T10:00:00')], now)[0].name, 'Ended');
  assert.equal(groupRuns([run('old', 'failed', '2026-11-26T10:00:00')], now)[0].name, 'Stopped or failed');
});

test('meta shows how long a live run has gone and how long ago a finished one ended (RD-05 moved spend out of the list)', () => {
  assert.equal(runMeta(run('a', 'running', '2026-12-03T14:59:40'), now), 'now');
  assert.equal(runMeta(run('a', 'running', '2026-12-03T14:46:00'), now), '14m');
  assert.equal(runMeta(run('a', 'paused', '2026-12-03T12:00:00'), now), '3h');
  assert.equal(runMeta(run('a', 'paused', '2026-11-30T12:00:00'), now), '3d');
  assert.equal(runMeta(run('a', 'completed', '2026-12-03T12:00:00', { spentUsd: '0.42' }), now), '3h');
  assert.equal(runMeta(run('a', 'completed', '2026-12-03T12:00:00'), now), '3h');
  assert.equal(runMeta({ runId: 'a', state: 'running', updatedAt: 'invalid' }, now), '');
});

test('agent states use the spec words and the context menu follows the run state', () => {
  assert.deepEqual(agentState('awaiting_approval'), { label: 'Waiting for you', icon: 'waiting' });
  assert.deepEqual(agentState('running'), { label: 'Working', icon: 'working' });
  assert.deepEqual(agentState('completed'), { label: 'Done', icon: 'done' });
  assert.deepEqual(agentState('failed'), { label: 'Failed', icon: 'failed' });
  assert.deepEqual(agentState('idle'), { label: 'Idle', icon: 'idle' });
  assert.deepEqual(agentState('uncertain'), { label: 'Needs reconciliation', icon: 'waiting' }, 'an interrupted write is not idle');
  assert.deepEqual(agentState('retryable'), { label: 'Interrupted', icon: 'blocked' });
  assert.deepEqual(agentState('stopped'), { label: 'Stopped', icon: 'stopped' });
  assert.deepEqual(agentState('something-new'), { label: 'State unknown', icon: 'idle' });
  for (const name of ['Needs you', 'Running', 'Stopped or failed', 'Done', 'Ended']) assert.match(groupId(name), /^run-group-[a-z0-9-]+$/, name);
  assert.equal(groupId('Needs you'), 'run-group-needs-you');
  const items = state => runMenuItems({ state }).map(item => item.label + (item.disabled ? ' (disabled)' : ''));
  // The menu offers the run header's actions for the state, then Open Inspector; nothing is disabled-but-visible (UI-53).
  assert.deepEqual(items('running'), ['Pause', 'Stop run…', 'Open Inspector']);
  assert.deepEqual(items('paused'), ['Resume', 'Stop run…', 'Open Inspector']);
  assert.deepEqual(items('awaiting_approval'), ['Open approval', 'Stop run…', 'Open Inspector']);
  for (const state of ['completed', 'failed', 'cancelled']) assert.deepEqual(items(state), ['Export transcript', 'Run again', 'Open Inspector'], state);
});

test('a run that needs you says how many approvals wait, from the count the summary carries', () => {
  assert.equal(waitingNote({ state: 'awaiting_approval', pendingApprovals: 1 }), '1 approval waiting');
  assert.equal(waitingNote({ state: 'awaiting_approval', pendingApprovals: 3 }), '3 approvals waiting');
  assert.equal(waitingNote({ state: 'needs_reconciliation', pendingApprovals: 0 }), 'Check what changed');
  assert.equal(waitingNote({ state: 'awaiting_approval', pendingApprovals: 0 }), 'Waiting for you');
  assert.equal(waitingNote({ state: 'completed', endReason: 'crew_finished' }), 'Ready to accept');
});
