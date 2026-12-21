import { test } from 'node:test';
import assert from 'node:assert/strict';
import { railCurrent, railSelect } from '../../src/app/renderer/frame/rail-model.mjs';
import { allLocal, healthLabel } from '../../src/app/renderer/status-model.mjs';

// RD-04: the v0.3 rail and the health items in the status bar.
function harness({ active = 'welcome', openRuns = [], runs = [] } = {}) {
  const calls = [];
  const context = { active, navigation: { openRuns }, runs, setSection: section => calls.push(['section', section]),
    dispatch: action => calls.push(['dispatch', action]), setCreating: value => calls.push(['creating', value]),
    newRun: () => calls.push(['newRun']) };
  return { calls, context };
}

test('Home is on for the Runs welcome page, Runs while a run or New run is in front, other sections as themselves', () => {
  assert.equal(railCurrent('runs', 'welcome'), 'home');
  assert.equal(railCurrent('runs', 'run-1'), 'runs');
  assert.equal(railCurrent('runs', 'new'), 'runs');
  assert.equal(railCurrent('review', 'welcome'), 'review');
});

test('Home closes New run and shows the welcome page', () => {
  const { calls, context } = harness({ active: 'new' });
  railSelect('home', context);
  assert.deepEqual(calls, [['creating', false], ['dispatch', { type: 'welcome' }], ['section', 'home']]);
});

test('Runs from Home reopens the last open run, else the newest run, else starts New run', () => {
  let h = harness({ openRuns: [{ runId: 'a' }, { runId: 'b' }], runs: [{ runId: 'c', updatedAt: '2026-12-20T00:00:00Z' }] });
  railSelect('runs', h.context);
  assert.deepEqual(h.calls.at(-1), ['dispatch', { type: 'openRun', runId: 'b' }]);
  h = harness({ runs: [{ runId: 'old', updatedAt: '2026-01-01T00:00:00Z' }, { runId: 'new', updatedAt: '2026-12-01T00:00:00Z' }] });
  railSelect('runs', h.context);
  assert.deepEqual(h.calls.at(-1), ['dispatch', { type: 'openRun', runId: 'new' }]);
  h = harness();
  railSelect('runs', h.context);
  assert.deepEqual(h.calls, [['section', 'runs'], ['newRun']]);
});

test('Runs while a run is already in front, and every other section, only switch the section', () => {
  let h = harness({ active: 'run-1', openRuns: [{ runId: 'run-1' }] });
  railSelect('runs', h.context);
  assert.deepEqual(h.calls, [['section', 'runs']]);
  h = harness();
  railSelect('settings', h.context);
  assert.deepEqual(h.calls, [['section', 'settings']]);
});

test('a reachable Ollama names its model count; other providers and unreachable ones show the name alone', () => {
  assert.equal(healthLabel({ provider: 'ollama', reachable: true, modelCount: 6 }), 'Ollama · 6 models');
  assert.equal(healthLabel({ provider: 'ollama', reachable: true, modelCount: 1 }), 'Ollama · 1 model');
  assert.equal(healthLabel({ provider: 'ollama', reachable: false, modelCount: 6 }), 'Ollama');
  assert.equal(healthLabel({ provider: 'ollama', reachable: true, modelCount: 0 }), 'Ollama');
  assert.equal(healthLabel({ provider: 'openai', reachable: true, modelCount: 9 }), 'OpenAI');
});

test('Local · no charge needs every connection local and the health check finished', () => {
  const ollama = { provider: 'ollama' }, openai = { provider: 'openai' };
  assert.equal(allLocal({ state: 'ready', connections: [ollama] }), true);
  assert.equal(allLocal({ state: 'ready', connections: [ollama, openai] }), false);
  assert.equal(allLocal({ state: 'ready', connections: [] }), false);
  assert.equal(allLocal({ state: 'loading', connections: [ollama] }), false);
});
