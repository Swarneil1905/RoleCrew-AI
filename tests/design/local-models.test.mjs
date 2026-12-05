import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { test } from 'node:test';
import { applyPullEvents, formatBytes, formatDate, isInstalled, percent, validModelName } from '../../src/app/renderer/models/local-model.mjs';

const event = (type, payload, at = '2026-12-05T10:00:00Z') => ({ type, at, payload: { connectionId: 'ollama', ...payload } });

test('download state follows progress, completion, failure and removal events', () => {
  let state = applyPullEvents({}, [event('model.pull_progress', { modelId: 'a:1b', status: 'pulling aaa', completed: 10, total: 100 })]);
  assert.deepEqual(state['a:1b'], { phase: 'downloading', status: 'pulling aaa', completed: 10, total: 100 });
  state = applyPullEvents(state, [event('model.pull_completed', { modelId: 'a:1b' })]);
  assert.equal(state['a:1b'].phase, 'done');
  state = applyPullEvents(state, [event('model.pull_failed', { modelId: 'b:1b', code: 'pull.disk_full', message: 'Free up space.' })]);
  assert.deepEqual(state['b:1b'], { phase: 'failed', code: 'pull.disk_full', message: 'Free up space.' });
  state = applyPullEvents(state, [event('model.removed', { modelId: 'a:1b' })]);
  assert.equal('a:1b' in state, false);
});

test('events from before this session, other connections and other types are ignored', () => {
  const old = event('model.pull_progress', { modelId: 'a', status: 's', completed: 1, total: 2 }, '2026-12-05T08:00:00Z');
  assert.deepEqual(applyPullEvents({}, [old], '2026-12-05T09:00:00Z'), {});
  assert.equal(Object.keys(applyPullEvents({}, [old])).length, 1);
  const other = { type: 'model.pull_progress', at: '2026-12-05T10:00:00Z', payload: { connectionId: 'openai', modelId: 'x', status: 's' } };
  assert.deepEqual(applyPullEvents({}, [other, { type: 'price.set', at: '2026-12-05T10:00:00Z', payload: {} }]), {});
});

test('the progress bar is a whole percent of the current layer, or unknown', () => {
  assert.equal(percent({ completed: 50, total: 200 }), 25);
  assert.equal(percent({ completed: 200, total: 200 }), 100);
  assert.equal(percent({ completed: 300, total: 200 }), 100);
  assert.equal(percent({ completed: null, total: null }), null);
  assert.equal(percent({ completed: 5, total: 0 }), null);
  assert.equal(percent(undefined), null);
});

test('sizes and dates read plainly', () => {
  assert.equal(formatBytes(2000000000), '2.0 GB');
  assert.equal(formatBytes(4700000000), '4.7 GB');
  assert.equal(formatBytes(1234567), '1.2 MB');
  assert.equal(formatBytes(512), '512 B');
  assert.equal(formatBytes(0), 'Unknown');
  assert.equal(formatDate('2026-12-01T10:00:00Z'), '1 Dec 2026');
  assert.equal(formatDate(null), 'Unknown');
});

test('model names match what the core accepts', () => {
  for (const good of ['llama3.2:3b', 'qwen2.5-coder:7b', 'hf.co/user/model:Q4_K_M']) assert.equal(validModelName(good), true, good);
  for (const bad of ['', 'bad name', '-x', 'a;b', 'x'.repeat(129)]) assert.equal(validModelName(bad), false, bad);
});

test('the recommended list has small, medium, large and coding models with sizes', async () => {
  const list = JSON.parse(await readFile(new URL('../../src/app/renderer/models/recommended.json', import.meta.url), 'utf8'));
  assert.deepEqual(list.map(item => item.label.split(',')[0]), ['Small', 'Medium', 'Large', 'Coding']);
  for (const item of list) { assert.equal(validModelName(item.model), true, item.model); assert.ok(item.sizeBytes > 0 && item.note); }
  assert.equal(isInstalled('llama3.2:3b', [{ model: 'llama3.2:3b' }]), true);
  assert.equal(isInstalled('llama3.2', [{ model: 'llama3.2:latest' }]), true);
  assert.equal(isInstalled('llama3.2:3b', [{ model: 'qwen2.5:14b' }]), false);
});
