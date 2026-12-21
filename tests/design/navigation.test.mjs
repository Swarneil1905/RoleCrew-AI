import { test } from 'node:test';
import assert from 'node:assert/strict';
import { navigate, restoreNavigation } from '../../src/app/renderer/navigation.js';

test('only a valid active Native summary reopens, and a deep link expands it', () => {
  const selected = navigate(restoreNavigation(null), { type: 'openRun', runId: 'first', summary: true });
  const restore = patch => restoreNavigation(JSON.stringify({ ...selected, ...patch }));
  assert.equal(restore().summary, true);
  assert.ok(!restore({ activeRunId: 'missing' }).summary);
  assert.ok(!restore({ summary: 'true' }).summary);
  assert.ok(!navigate(restore(), { type: 'selectTab', tab: 'diff' }).summary);
});

const empty = () => restoreNavigation(null);
const open = (s, runId) => navigate(s, { type: 'openRun', runId });
const close = (s, runId) => navigate(s, { type: 'closeRun', runId });

test('opening and closing tabs retain their order and select the adjacent run', () => {
  const two = open(open(empty(), 'one'), 'two');
  assert.deepEqual(open(two, 'one').openRuns, two.openRuns);
  assert.equal(close(two, 'one').activeRunId, 'two');
  assert.equal(close(two, 'two').activeRunId, 'one');
  assert.equal(close(open(two, 'one'), 'one').activeRunId, 'two');
  assert.equal(close(close(two, 'one'), 'two').activeRunId, null);
  assert.strictEqual(close(two, 'unknown'), two);
});

test('run views, the Trace view and the section update independently and survive profile reload', () => {
  let state = open(empty(), 'one');
  state = navigate(state, { type: 'selectTab', tab: 'diff' });
  state = open(state, 'two');
  state = navigate(state, { type: 'selectPanel', panelTab: 'Output' });
  state = navigate(state, { type: 'setSection', section: 'crews' });
  assert.deepEqual(state.openRuns, [{ runId: 'one', tab: 'diff' }, { runId: 'two', tab: 'thread' }]);
  assert.equal(state.panelTab, 'Output');
  assert.equal(state.section, 'crews');
  assert.deepEqual(restoreNavigation(JSON.stringify(state)), state);
  assert.equal(open(state, 'one').section, 'runs');
  const welcome = navigate(state, { type: 'welcome' });
  assert.equal(welcome.activeRunId, null);
  assert.deepEqual(welcome.openRuns, state.openRuns);
  assert.equal(welcome.section, 'runs');
  assert.strictEqual(navigate(state, { type: 'toggleSplit' }), state, 'RD-05: split view is gone, so the action changes nothing');
});

test('sub-tabs cycle per run and deep links carry their target', () => {
  let state = open(open(empty(), 'one'), 'two');
  const tabOf = (s, runId) => s.openRuns.find(run => run.runId === runId);
  for (const expected of ['diff', 'ledger', 'inspector', 'thread']) {
    state = navigate(state, { type: 'cycleTab', delta: 1 });
    assert.equal(tabOf(state, 'two').tab, expected);
  }
  state = navigate(state, { type: 'cycleTab', delta: -1 });
  assert.equal(tabOf(state, 'two').tab, 'inspector');
  state = navigate(state, { type: 'selectTab', tab: 'thread' });
  assert.deepEqual(tabOf(state, 'two'), { runId: 'two', tab: 'thread' });
  assert.equal(tabOf(state, 'one').tab, 'thread', 'each run keeps its own view');
  state = navigate(state, { type: 'selectTab', tab: 'diff', diffPath: 'src/Returns.cs' });
  assert.deepEqual(tabOf(state, 'two'), { runId: 'two', tab: 'diff', diffPath: 'src/Returns.cs' });
  state = navigate(state, { type: 'selectTab', tab: 'inspector', spanSeq: 12 });
  assert.equal(tabOf(state, 'two').spanSeq, 12);
  state = navigate(navigate(state, { type: 'openRun', runId: 'one' }), { type: 'openRun', runId: 'two' });
  assert.equal(tabOf(state, 'two').tab, 'inspector', 'returning to a run restores its sub-tab');
  assert.strictEqual(navigate(state, { type: 'selectTab', tab: 'bogus' }), state);
  assert.equal(restoreNavigation(JSON.stringify(state)).openRuns[1].diffPath, 'src/Returns.cs');
});

test('an approval link keeps its cited proposal, or the lack of one, until a file is chosen from the list', () => {
  const tabOf = (state, id) => state.openRuns.find(run => run.runId === id);
  let state = navigate(restoreNavigation('null'), { type: 'openRun', runId: 'one' });
  state = navigate(state, { type: 'selectTab', tab: 'diff', diffPath: 'src/A.cs', diffProposal: 't1/p1', diffSeq: 7 });
  assert.equal(tabOf(state, 'one').diffProposal, 't1/p1');
  assert.equal(restoreNavigation(JSON.stringify(state)).openRuns[0].diffProposal, 't1/p1');
  assert.equal(restoreNavigation(JSON.stringify(state)).openRuns[0].diffSeq, 7, 'the request position survives a restart');
  state = navigate(state, { type: 'selectTab', tab: 'diff', diffPath: 'src/A.cs', diffProposal: null, diffSeq: 7 });
  assert.equal('diffSeq' in tabOf(state, 'one'), false, 'a position without a proposal means nothing');
  assert.strictEqual(restoreNavigation(JSON.stringify(state)).openRuns[0].diffProposal, null, 'an uncited link stays uncited after restore');
  state = navigate(state, { type: 'selectTab', tab: 'thread' });
  assert.strictEqual(tabOf(state, 'one').diffProposal, null, 'switching tabs keeps the link');
  state = navigate(state, { type: 'selectTab', tab: 'diff', diffPath: 'src/B.cs' });
  assert.equal('diffProposal' in tabOf(state, 'one'), false, 'choosing a file shows its latest revision');
  assert.equal('diffSeq' in tabOf(state, 'one'), false);
  const saved = JSON.stringify({ version: 1, openRuns: [{ runId: 'one', diffProposal: 'orphan' }, { runId: 'two', diffPath: 'x', diffProposal: 5 }] });
  assert.deepEqual(restoreNavigation(saved).openRuns.map(run => 'diffProposal' in run), [false, false]);
});

test('corrupt, incompatible or partially invalid saved navigation recovers without inventing run ids', () => {
  for (const input of ['invalid', 'null', '[]', '{"version":99}']) assert.deepEqual(restoreNavigation(input), empty());
  const saved = { ...empty(), section: 'bad', panelTab: 'unknown', activeRunId: 'missing', split: 'yes',
    openRuns: [null, { runId: 'one', tab: 'bad', split: 'yes', pair: 'inspector', diffPath: 4, spanSeq: -1 }, { runId: 'one', tab: 'diff' },
      { runId: 'welcome' }] };
  assert.deepEqual(restoreNavigation(JSON.stringify(saved)), { ...empty(), openRuns: [{ runId: 'one', tab: 'thread' }] },
    'saved split and pair fields from before RD-05 are dropped');
});
