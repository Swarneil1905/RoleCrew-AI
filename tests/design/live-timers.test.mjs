import test from 'node:test';
import assert from 'node:assert/strict';
import { ThreadHistory } from '../../src/app/renderer/thread-model.mjs';
import { runChecks } from '../../src/app/renderer/run-checks.mjs';
import { rulerLabels, traceRange, traceStats } from '../../src/app/renderer/inspector-model.mjs';
import { runMeta } from '../../src/app/renderer/sidebar-model.mjs';
import { runSpendLabel } from '../../src/app/renderer/ledger-model.mjs';
import { budgetMeter } from '../../src/app/renderer/status-model.mjs';

// QA-07 (#272): live numbers and checks that only pass when there is something to pass.
const check = (checks, id) => checks.find(item => item.id === id);

test('a check with nothing to judge yet says Not yet, never pass', () => {
  const checks = runChecks({ run: { budgetUsd: '5.00', spentUsd: '0.10' }, history: new ThreadHistory(), connected: true });
  assert.deepEqual([check(checks, 'review').status, check(checks, 'review').detail], ['notyet', 'Nothing to review yet']);
});

test('the writer check names the crew writer before any branch exists', () => {
  const run = { budgetUsd: '0', spentUsd: null, agents: [{ name: 'patch-author', writes: true }, { name: 'patch-reviewer', writes: false }] };
  const writer = check(runChecks({ run, history: new ThreadHistory(), connected: true }), 'writer');
  assert.deepEqual([writer.status, writer.detail], ['pass', 'only patch-author can write']);
  const none = check(runChecks({ run: { ...run, agents: [{ name: 'assistant', writes: false }] }, history: new ThreadHistory(), connected: true }), 'writer');
  assert.deepEqual([none.status, none.detail], ['pass', 'No agent in this crew can write']);
});

test('a zero budget does not turn unreported usage into free usage', () => {
  const run = { budgetUsd: '0', spentUsd: null };
  const budget = check(runChecks({ run, history: new ThreadHistory(), connected: true }), 'budget');
  assert.deepEqual([budget.status, budget.detail], ['warn', 'Price unknown for some usage']);
  assert.equal(runSpendLabel(run), 'Cost unknown');
  assert.equal(runSpendLabel({ ...run, spentUsd: '0' }), 'Free, local');
  assert.equal(runSpendLabel({ budgetUsd: '5.00', spentUsd: null }), 'Price unknown');
  assert.equal(runSpendLabel({ budgetUsd: '5.00', spentUsd: '0.84' }), '$0.84');
  assert.equal(budgetMeter(run).label, 'Cost unknown');
});

test('ruler labels never repeat, whatever the run length', () => {
  for (const total of [900, 8000, 45000, 130000, 274000, 3 * 3600000])
    assert.equal(new Set(rulerLabels(total)).size, 6, 'unique labels for ' + total);
  assert.deepEqual(rulerLabels(274000), ['0s', '55s', '1m 50s', '2m 44s', '3m 39s', '4m 34s']);
  assert.deepEqual(rulerLabels(8000), ['0s', '1.6s', '3.2s', '4.8s', '6.4s', '8s']);
});

test('an open span runs to now, so Duration grows while the run is live', () => {
  const spans = [{ spanId: 'run', name: 'run', startedAt: '2026-12-13T12:00:00Z', endedAt: null, attributes: [], events: [] },
    { spanId: 'a', parentSpanId: 'run', name: 'approval', startedAt: '2026-12-13T12:00:00Z', endedAt: '2026-12-13T12:00:10Z', attributes: [], events: [] }];
  const now = Date.parse('2026-12-13T12:02:00Z');
  assert.deepEqual(traceRange(spans, now), [Date.parse('2026-12-13T12:00:00Z'), now]);
  assert.equal(traceStats(spans, null, now).duration, 120000);
  const closed = spans.map(span => ({ ...span, endedAt: '2026-12-13T12:00:30Z' }));
  assert.equal(traceStats(closed, null, now).duration, 30000, 'a finished run keeps its own end');
});

test('a live run in the runs list shows time since it started, a finished one its spend or last update', () => {
  const now = new Date('2026-12-13T12:04:00Z');
  const live = { state: 'running', createdAt: '2026-12-13T12:00:00Z', updatedAt: '2026-12-13T12:03:50Z', spentUsd: null };
  assert.equal(runMeta(live, now), '4m');
  assert.equal(runMeta({ ...live, state: 'completed', updatedAt: '2026-12-13T11:00:00Z' }, now), '1h');
});
