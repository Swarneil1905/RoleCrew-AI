import { test } from 'node:test';
import assert from 'node:assert/strict';
import { navigate, restoreNavigation } from '../../src/app/renderer/navigation.js';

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

test('run tabs, split, panel and section update independently and survive profile reload', () => {
  let state = open(empty(), 'one');
  state = navigate(state, { type: 'selectTab', tab: 'diff' });
  state = navigate(state, { type: 'toggleSplit' });
  state = open(state, 'two');
  state = navigate(state, { type: 'selectPanel', panelTab: 'Output' });
  state = navigate(state, { type: 'setSection', section: 'crews' });
  assert.deepEqual(state.openRuns, [{ runId: 'one', tab: 'diff' }, { runId: 'two', tab: 'thread' }]);
  assert.equal(state.split, true);
  assert.equal(state.panelTab, 'Output');
  assert.equal(state.section, 'crews');
  assert.deepEqual(restoreNavigation(JSON.stringify(state)), state);
  assert.equal(open(state, 'one').section, 'runs');
  assert.equal(navigate(state, {type: 'toggleSplit'}).split, false);
  const welcome = navigate(state, { type: 'welcome' });
  assert.equal(welcome.activeRunId, null);
  assert.deepEqual(welcome.openRuns, state.openRuns);
  assert.equal(welcome.section, 'runs');
});

test('corrupt, incompatible or partially invalid saved navigation recovers without inventing run ids', () => {
  for (const input of ['invalid', 'null', '[]', '{"version":99}']) assert.deepEqual(restoreNavigation(input), empty());
  const saved = { ...empty(), section: 'bad', panelTab: 'unknown', activeRunId: 'missing', split: 'yes',
    openRuns: [null, { runId: 'one', tab: 'bad' }, { runId: 'one', tab: 'diff' }, { runId: 'welcome' }] };
  assert.deepEqual(restoreNavigation(JSON.stringify(saved)), { ...empty(), openRuns: [{ runId: 'one', tab: 'thread' }] });
});
