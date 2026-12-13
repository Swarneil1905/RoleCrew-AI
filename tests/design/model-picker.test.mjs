import assert from 'node:assert/strict';
import { test } from 'node:test';
import { announce, buildOptions, maxShown, moveActive } from '../../src/app/design/model-picker.js';

const model = (connectionId, modelId, over = {}) => ({ modelId, name: modelId, connectionId, provider: connectionId, location: 'cloud', contextWindow: 128000,
  supportsTools: true, supportsVision: false, inputPerMillion: '0.15', outputPerMillion: '0.60', priceSource: 'bundled', priceAsOf: '2026-11-01', enabled: true, ...over });
const providers = [{ id: 'ollama', name: 'Ollama', configured: true }, { id: 'openai', name: 'OpenAI', configured: true },
  { id: 'anthropic', name: 'Anthropic', configured: false }, { id: 'kimi', name: 'Kimi', configured: false }];
const models = [model('openai', 'gpt-4o-mini'), model('ollama', 'llama3.2:3b', { location: 'local', inputPerMillion: '0', outputPerMillion: '0', priceSource: 'local' }),
  model('openai', 'gpt-5-preview', { inputPerMillion: null, outputPerMillion: null, priceSource: 'unknown', supportsVision: true }), model('openai', 'old', { enabled: false })];

test('options are grouped by configured provider in the given order, and disabled models are left out', () => {
  const { groups, items } = buildOptions(models, providers);
  assert.deepEqual(groups.map(g => [g.provider.id, g.options.map(o => o.label)]), [['ollama', ['llama3.2:3b']], ['openai', ['gpt-4o-mini', 'gpt-5-preview']]]);
  assert.equal(items.length, 5);
  assert.deepEqual(items.slice(3).map(i => [i.kind, i.label]), [['setup', 'Set up Anthropic'], ['setup', 'Set up Kimi']], 'unconfigured providers come last');
});

test('each option carries context, tools and vision badges and a price or "Price unknown"', () => {
  const [, openai] = buildOptions(models, providers).groups;
  assert.deepEqual([openai.options[0].context, openai.options[0].tools, openai.options[0].vision, openai.options[0].price], ['128K', true, false, '$0.15 in, $0.60 out per million']);
  assert.deepEqual([openai.options[1].vision, openai.options[1].price], [true, 'Price unknown']);
});

test('local models read "Free, local" instead of zero dollars per million (QA-13)', () => {
  const [ollama] = buildOptions(models, providers).groups;
  assert.equal(ollama.options[0].price, 'Free, local');
});

test('typing filters by model, id or provider name, case blind, and keeps matching Set up rows', () => {
  assert.deepEqual(buildOptions(models, providers, 'GPT-5').items.map(i => i.label), ['gpt-5-preview']);
  assert.deepEqual(buildOptions(models, providers, 'ollama').items.map(i => i.label), ['llama3.2:3b']);
  assert.deepEqual(buildOptions(models, providers, 'kim').items.map(i => i.label), ['Set up Kimi']);
  assert.equal(buildOptions(models, providers, 'zzz').items.length, 0);
});

test('500 models render only the first batch and say how many are hidden; filtering is fast', () => {
  const many = Array.from({ length: 500 }, (_, i) => model('openai', 'vendor/model-' + i));
  const started = performance.now();
  const wide = buildOptions(many, providers);
  const narrow = buildOptions(many, providers, 'model-49');
  assert.ok(performance.now() - started < 100);
  assert.equal(wide.groups[0].options.length, maxShown);
  assert.deepEqual([wide.total, wide.hidden], [500, 400]);
  assert.equal(narrow.total, 11);
  assert.match(announce(wide), /500 models, showing the first 100/);
  assert.equal(announce(narrow), '11 models.');
  assert.equal(announce(buildOptions(models, providers, 'zzz')), 'No models match.');
});

test('arrow keys wrap, Home and End jump, and an empty list has no active option', () => {
  assert.equal(moveActive(-1, 'ArrowDown', 3), 0);
  assert.equal(moveActive(2, 'ArrowDown', 3), 0);
  assert.equal(moveActive(0, 'ArrowUp', 3), 2);
  assert.equal(moveActive(1, 'End', 3), 2);
  assert.equal(moveActive(1, 'Home', 3), 0);
  assert.equal(moveActive(0, 'ArrowDown', 0), -1);
});
