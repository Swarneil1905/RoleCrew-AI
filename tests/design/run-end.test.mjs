import test from 'node:test';
import assert from 'node:assert/strict';
import { ending, headerActions, rerunSeed, runStateOf, stopConfirm } from '../../src/app/renderer/run-end-model.mjs';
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
  assert.deepEqual(end.actions, ['raise']);
  assert.equal(tone(run('round_limit')), 'muted');
  assert.equal(stepLabel(run('round_limit')), 'Stopped');
});

test('a finished crew waits for the owner to accept, and sits under Needs you', () => {
  assert.deepEqual(ending(run('crew_finished')).actions, ['accept']);
  assert.equal(groupRuns([run('crew_finished')], new Date('2026-12-06T12:00:00Z'))[0].name, 'Needs you');
  assert.equal(groupRuns([run('round_limit')], new Date('2026-12-06T12:00:00Z'))[0].name, 'Stopped or failed');
});

test('only an ended run with applied changes offers Keep changes alongside any rerun', () => {
  for (const endReason of ['round_limit', 'budget', 'stalled', 'owner_stopped', 'failed']) {
    const state = endReason === 'failed' ? 'failed' : ['owner_stopped', 'stalled'].includes(endReason) ? 'cancelled' : 'completed';
    const stopped = run(endReason, { state, maxTokens: 16000, appliedChanges: 1 });
    assert.deepEqual(ending(stopped).actions, ['round_limit', 'budget'].includes(endReason) ? ['keep', 'raise'] : ['keep']);
    assert.equal(ending({ ...stopped, appliedChanges: 0 }).actions.includes('keep'), false);
    assert.equal(ending({ ...stopped, state: 'running' }), null);
  }
  assert.deepEqual(ending(run('crew_finished', { appliedChanges: 1 })).actions, ['accept']);
  assert.deepEqual(ending(run('accepted', { appliedChanges: 1 })).actions, []);
});

test('only recorded writer branches provide merge commands, never private copies or shell text', async () => {
  const { mergeCommands } = await import('../../src/app/renderer/run-end-model.mjs');
  const appliedBranches = ['rolecrew/r/lead', 'rolecrew/r/patch-author'];
  const kept = run('accepted', { appliedChanges: 2, appliedBranches });
  assert.deepEqual(mergeCommands(kept), [
    { branch: 'rolecrew/r/lead', command: 'git merge -- rolecrew/r/lead' },
    { branch: 'rolecrew/r/patch-author', command: 'git merge -- rolecrew/r/patch-author' }
  ]);
  assert.deepEqual(mergeCommands({ ...kept, plainFolder: true }), []);
  assert.deepEqual(mergeCommands({ ...kept, appliedBranches: ['rolecrew/other/lead', 'rolecrew/r/lead;echo', '-bad'] }), []);
  assert.deepEqual(mergeCommands(run('round_limit', { worktreeBranch: 'rolecrew/r/lead' })), []);
});

test('a run that has not ended has no ending, and an old run never reads Done', () => {
  assert.equal(ending({ state: 'running', endReason: null }), null);
  assert.equal(ending({ state: 'completed' }), null);
  assert.equal(runStateOf({ state: 'running' }).label, 'Running');
  assert.equal(runStateOf(run('budget')).label, 'Stopped');
  // QA-08: a run recorded before end reasons existed cannot say whether its goal was met.
  assert.equal(runStateOf({ state: 'completed' }).label, 'Ended');
  assert.equal(statusLabel(run(undefined)), 'Ended');
  assert.equal(stepLabel(run(undefined)), 'Ended');
  assert.equal(tone(run(undefined)), 'muted');
  assert.equal(statusLabel(run(undefined, { state: 'cancelled' })), 'Stopped');
});

// QA-12: the way out of the stop confirm names what keeps happening, so a paused run is never told it keeps running.
test('the stop confirm keeps the run in the state it is in', () => {
  assert.equal(stopConfirm({ state: 'running' }).keep, 'Keep running');
  assert.equal(stopConfirm({ state: 'awaiting_approval' }).keep, 'Keep running');
  assert.equal(stopConfirm({ state: 'paused' }).keep, 'Keep paused');
  assert.equal(stopConfirm({ state: 'paused' }).stop, 'Confirm stop');
});

test('Run again seeds a new run; raising doubles the limit', () => {
  assert.deepEqual(rerunSeed(run('round_limit'), false), { goal: 'Fix the header', workspace: 'C:/work', crew: 'sales', rounds: undefined, budget: undefined });
  assert.equal(rerunSeed(run('round_limit'), true).rounds, 2);
  assert.equal(rerunSeed(run('round_limit', { maxRounds: null }), true).rounds, 2);
});

test('the raised limit stops at the protocol maximum, and the action disappears there', () => {
  assert.equal(rerunSeed(run('round_limit', { maxRounds: 70 }), true).rounds, 100);
  assert.deepEqual(ending(run('round_limit', { maxRounds: 100 })).actions, []);
});

test('a budget stop offers a run with double the token and dollar budget', () => {
  const stopped = run('budget', { maxTokens: 16000, budgetUsd: '1.5' });
  assert.deepEqual(ending(stopped).actions, ['raise']);
  assert.deepEqual(rerunSeed(stopped, true).budget, { maxTokens: 32000, maxUsd: '3' });
  assert.deepEqual(rerunSeed(run('budget', { maxTokens: 16000, budgetUsd: '0' }), true).budget, { maxTokens: 32000, maxUsd: '0' });
  assert.equal(rerunSeed(run('budget', { maxTokens: 16000 }), false).budget, undefined);
  assert.equal(rerunSeed(run('round_limit'), true).budget, undefined);
  assert.deepEqual(ending(run('budget')).actions, [], 'an old run without a recorded token budget cannot be raised');
});

test('only the larger-budget action carries the stopped run to runs.start for this crew and goal', async () => {
  const { startParams, launchBudget, submitRun } = await import('../../src/app/renderer/newrun/new-run-model.mjs');
  const stopped = run('budget', { maxTokens: 16000, budgetUsd: '0' });
  const seed = rerunSeed(stopped, true);
  const card = { id: 'sales', limit: 16000 };
  const base = { card, rows: [], fallback: { connectionId: 'ollama', modelId: 'local' }, goal: seed.goal, workspace: seed.workspace };
  const raised = launchBudget(base, seed, 8000);
  const attempts = [];
  const client = { async request(method, params) {
    if (method === 'runs.prepareBudgetIncrease') {
      assert.deepEqual(params, { runId: 'r' });
      return { increaseId: 'choice-' + attempts.length };
    }
    assert.equal(method, 'runs.start');
    attempts.push(params.budgetIncreaseId);
    assert.equal(params.budget.maxTokens, 32000);
    if (attempts.length === 1) throw new Error('Folder copy failed');
  } };
  await assert.rejects(submitRun(client, { ...base, ...raised }), /Folder copy failed/);
  await submitRun(client, { ...base, ...raised });
  assert.deepEqual(attempts, ['choice-0', 'choice-1']);
  for (const change of [{ card: { id: 'other', limit: 7000 } }, { goal: 'Another task' }, { workspace: 'elsewhere' }]) {
    const draft = { ...base, ...change };
    const limits = launchBudget(draft, seed, 8000);
    assert.equal(limits.raiseBudgetFromRunId, undefined);
    const safe = startParams({ ...draft, ...limits });
    assert.equal(safe.budget.maxTokens, Math.min(draft.card.limit, 8000));
  }
  assert.equal(launchBudget(base, { ...seed, raiseBudgetFromRunId: undefined }, null).budget, undefined);
  assert.equal(launchBudget(base, rerunSeed(stopped, false), null).budget, undefined);
});

test('the raised budget reaches runs.start', async () => {
  const { startParams } = await import('../../src/app/renderer/newrun/new-run-model.mjs');
  const lead = { connectionId: 'ollama', modelId: 'qwen3:8b' };
  const base = { card: {}, rows: [], fallback: lead, goal: 'g', workspace: 'w', picked: {} };
  assert.deepEqual(startParams({ ...base, budget: { maxTokens: 32000, maxUsd: '3' } }).budget, { maxTokens: 32000, maxUsd: '3' });
  assert.equal('budget' in startParams(base), false);
});

test('the doubled budget stays valid for the protocol', () => {
  const usd = /^(0|[1-9][0-9]{0,17})(\.[0-9]{1,9})?$/;
  for (const budgetUsd of ['0.0000001', '0.15', '1.5', '0', undefined])
    assert.match(rerunSeed(run('budget', { maxTokens: 10, budgetUsd }), true).budget.maxUsd, usd, String(budgetUsd));
  assert.equal(rerunSeed(run('budget', { maxTokens: 10, budgetUsd: '0.0000001' }), true).budget.maxUsd, '0.0000002');
  assert.equal(rerunSeed(run('budget', { maxTokens: 10, budgetUsd: '100000000.000000001' }), true).budget.maxUsd, '200000000.000000002');
  assert.equal(rerunSeed(run('budget', { maxTokens: 10, budgetUsd: '999999999999999999' }), true).budget.maxUsd, '999999999999999999.999999999');
  assert.equal(rerunSeed(run('budget'), true).budget, undefined, 'no recorded token budget means nothing to double');
});

test('every Stopped ending uses the stop icon, not the blocked square', () => {
  for (const reason of ['owner_stopped', 'round_limit', 'budget', 'stalled']) assert.equal(ending(run(reason)).icon, 'stopped', reason);
  assert.equal(runStateOf({ state: 'cancelled' }).icon, 'stopped');
});

// The run header offers only what the run can do now, so nothing in it is shown disabled.
test('the run header actions fit the run state', () => {
  const actions = state => headerActions({ state, endReason: state === 'completed' ? 'accepted' : undefined });
  assert.deepEqual(actions('running'), ['pause', 'stop']);
  assert.deepEqual(actions('paused'), ['resume', 'stop']);
  assert.deepEqual(actions('awaiting_approval'), ['approval', 'stop']);
  assert.deepEqual(actions('planned'), ['stop']);
  assert.deepEqual(actions('needs_reconciliation'), ['stop']);
  for (const state of ['completed', 'failed', 'cancelled']) assert.deepEqual(actions(state), ['export'], state);
});
