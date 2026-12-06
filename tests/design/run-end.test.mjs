import test from 'node:test';
import assert from 'node:assert/strict';
import { ending, rerunSeed, runStateOf } from '../../src/app/renderer/run-end-model.mjs';
import { statusLabel, tone, stepLabel } from '../../src/app/renderer/layouts/native-model.mjs';
import { groupRuns } from '../../src/app/renderer/sidebar-model.mjs';

const run = (endReason, extra = {}) => ({ runId: 'r', crewId: 'crew:sales', goal: 'Fix the header', state: 'completed', endReason,
  endDetail: 'The huddle reached its limit of 1 round.', pendingApprovals: 0, updatedAt: '2026-12-06T10:00:00Z',
  workspace: 'C:/work', crewFile: 'sales', maxRounds: 1, ...extra });

test('only an accepted run is Done', () => {
  assert.equal(statusLabel(run('accepted')), 'Done');
  for (const reason of ['round_limit', 'budget', 'stalled', 'owner_stopped']) assert.equal(statusLabel(run(reason)), 'Stopped', reason);
  assert.equal(statusLabel(run('failed', { state: 'failed' })), 'Failed');
  assert.equal(statusLabel(run('crew_finished')), 'Waiting for you');
});

test('a round-limit run says why and offers Run again and a raised limit', () => {
  const end = ending(run('round_limit'));
  assert.equal(end.label, 'Stopped');
  assert.equal(end.text, 'The huddle reached its limit of 1 round.');
  assert.deepEqual(end.actions, ['again', 'raise']);
  assert.equal(tone(run('round_limit')), 'muted');
  assert.equal(stepLabel(run('round_limit')), 'Stopped');
});

test('a finished crew waits for the owner to accept, and sits under Needs you', () => {
  assert.deepEqual(ending(run('crew_finished')).actions, ['accept', 'again']);
  assert.equal(groupRuns([run('crew_finished')], new Date('2026-12-06T12:00:00Z'))[0].name, 'Needs you');
  assert.equal(groupRuns([run('round_limit')], new Date('2026-12-06T12:00:00Z'))[0].name, 'Done today');
});

test('a run that has not ended has no ending, and an old run keeps its state word', () => {
  assert.equal(ending({ state: 'running', endReason: null }), null);
  assert.equal(ending({ state: 'completed' }), null);
  assert.equal(runStateOf({ state: 'running' }).label, 'Running');
  assert.equal(runStateOf(run('budget')).label, 'Stopped');
});

test('Run again seeds a new run; raising doubles the limit', () => {
  assert.deepEqual(rerunSeed(run('round_limit'), false), { goal: 'Fix the header', workspace: 'C:/work', crew: 'sales', rounds: undefined });
  assert.equal(rerunSeed(run('round_limit'), true).rounds, 2);
  assert.equal(rerunSeed(run('round_limit', { maxRounds: null }), true).rounds, 2);
});

test('the raised limit stops at the protocol maximum, and the action disappears there', () => {
  assert.equal(rerunSeed(run('round_limit', { maxRounds: 70 }), true).rounds, 100);
  assert.deepEqual(ending(run('round_limit', { maxRounds: 100 })).actions, ['again']);
});
