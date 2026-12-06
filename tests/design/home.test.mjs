import assert from 'node:assert/strict';
import { test } from 'node:test';
import { recentRuns, setupSummary, templates } from '../../src/app/renderer/home/home-model.mjs';

test('setup summary counts ready checks and names what needs attention', () => {
  assert.equal(setupSummary(null).state, 'unknown');
  const all = setupSummary([{ name: 'Git', status: 'found', detail: '2.47' }]);
  assert.deepEqual([all.state, all.headline], ['ready', 'Everything is set up.']);
  const some = setupSummary([{ name: 'Git', status: 'found', detail: '2.47' }, { name: 'Codex', status: 'needs_sign_in', detail: 'x', fix: 'Run codex login.' },
    { name: 'Ollama', status: 'missing', detail: 'none', fix: 'Install it.' }]);
  assert.equal(some.headline, '2 of 3 setup items need attention.');
  assert.deepEqual(some.rows.map(row => [row.label, row.detail]), [['Ready', '2.47'], ['Needs sign-in', 'Run codex login.'], ['Not installed', 'Install it.']]);
});

test('recent runs are newest first and limited; templates get names and a fallback', () => {
  const runs = Array.from({ length: 7 }, (_, i) => ({ runId: 'r' + i, updatedAt: `2026-12-0${i + 1}T10:00:00Z` }));
  assert.deepEqual(recentRuns(runs).map(run => run.runId), ['r6', 'r5', 'r4', 'r3', 'r2']);
  assert.deepEqual(templates(['bug-fix', 'mine']).map(t => t.name), ['Bug fix', 'mine']);
  assert.equal(templates(['mine'])[0].blurb, 'A saved crew.');
});
