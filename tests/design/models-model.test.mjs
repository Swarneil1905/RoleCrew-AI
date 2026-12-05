import assert from 'node:assert/strict';
import { test } from 'node:test';
import { providerCatalog, providerStatus, keyNote, cloudNotice, filterModels, contextLabel, priceLabel, parsePrice } from '../../src/app/renderer/models/models-model.mjs';
import { providerMarks } from '../../src/app/design/ProviderMark.js';

const model = (over = {}) => ({ modelId: 'm', name: 'M', connectionId: 'openai', provider: 'openai', location: 'cloud', contextWindow: 128000,
  supportsTools: true, supportsVision: false, inputPerMillion: '0.15', outputPerMillion: '0.60', priceSource: 'bundled', priceAsOf: '2026-11-01',
  enabled: true, ...over });

test('the catalog lists the seven API providers, each with a mark, a location and an HTTPS endpoint (HTTP only for Ollama)', () => {
  assert.deepEqual(providerCatalog.map(p => p.id), ['ollama', 'openrouter', 'openai', 'anthropic', 'gemini', 'deepseek', 'kimi']);
  for (const p of providerCatalog) {
    assert.ok(providerMarks[p.id], p.id);
    assert.equal(p.location, p.id === 'ollama' ? 'local' : 'cloud');
    assert.match(p.endpoint, p.id === 'ollama' ? /^http:\/\/localhost:11434$/ : /^https:\/\//);
  }
});

test('status names the four states and the untested one', () => {
  const cloud = providerCatalog.find(p => p.id === 'openai');
  const local = providerCatalog[0];
  assert.equal(providerStatus(cloud, undefined, null).id, 'not-set-up');
  assert.equal(providerStatus(cloud, { credentialStored: false }, null).id, 'not-set-up');
  assert.equal(providerStatus(cloud, { credentialStored: true }, null).label, 'Not tested');
  assert.equal(providerStatus(cloud, { credentialStored: true }, { reachable: true }).label, 'Connected');
  assert.equal(providerStatus(cloud, { credentialStored: true }, { reachable: false, code: 'provider.auth' }).label, 'Key rejected');
  assert.equal(providerStatus(cloud, { credentialStored: true }, { reachable: false, code: 'provider.unreachable' }).label, 'Unreachable');
  assert.equal(providerStatus(local, { credentialStored: false }, { reachable: true }).label, 'Connected');
  assert.equal(providerStatus(local, { credentialStored: false }, { reachable: false, code: 'provider.unreachable' }).label, 'Unreachable');
  assert.equal(providerStatus(local, { credentialStored: false }, null).label, 'Not tested');
});

test('the saved-key note shows the date and never anything key-like', () => {
  assert.equal(keyNote({ credentialStored: false }), null);
  assert.equal(keyNote({ credentialStored: true, credentialChangedAt: '2026-12-05T09:30:00Z' }),
    'Saved in Windows Credential Manager, changed 5 Dec 2026');
  assert.equal(keyNote({ credentialStored: true, credentialChangedAt: null }), 'Saved in Windows Credential Manager');
  assert.equal(keyNote({ credentialStored: true, credentialChangedAt: 'garbage' }), 'Saved in Windows Credential Manager');
});

test('cloud providers carry the data-leaves-this-computer notice', () => {
  assert.equal(cloudNotice(providerCatalog[2]), 'Calls to OpenAI leave this computer and are billed to your key.');
  assert.equal(cloudNotice(providerCatalog[0]), null);
});

test('filters combine: search, local or cloud, tools and vision', () => {
  const all = [model({ modelId: 'a', name: 'Alpha' }), model({ modelId: 'b', name: 'Beta', location: 'local', supportsTools: false, supportsVision: true }),
    model({ modelId: 'c', name: 'Gamma', supportsTools: null })];
  const ids = f => filterModels(all, f).map(m => m.modelId);
  assert.deepEqual(ids({}), ['a', 'b', 'c']);
  assert.deepEqual(ids({ query: 'alp' }), ['a']);
  assert.deepEqual(ids({ query: 'gam' }), ['c']);
  assert.deepEqual(ids({ location: 'local' }), ['b']);
  assert.deepEqual(ids({ tools: true }), ['a']);
  assert.deepEqual(ids({ vision: true }), ['b']);
  assert.deepEqual(ids({ location: 'cloud', tools: true, query: 'a' }), ['a']);
});

test('labels: context size, price and where the price came from', () => {
  assert.equal(contextLabel(128000), '128K');
  assert.equal(contextLabel(1000000), '1M');
  assert.equal(contextLabel(null), 'Unknown');
  assert.deepEqual(priceLabel(model()), { input: '$0.15', output: '$0.60', source: 'Bundled table, as of 2026-11-01', known: true });
  assert.equal(priceLabel(model({ priceSource: 'user', priceAsOf: null })).source, 'Set by you');
  assert.equal(priceLabel(model({ priceSource: 'provider_api' })).source, 'From the provider');
  assert.equal(priceLabel(model({ location: 'local', priceSource: 'local', inputPerMillion: '0', outputPerMillion: '0' })).source, 'Free, runs locally');
  assert.deepEqual(priceLabel(model({ inputPerMillion: null, outputPerMillion: null, priceSource: 'unknown' })),
    { input: 'Price unknown', output: 'Price unknown', source: 'No price yet', known: false });
});

test('a user price is a non-negative decimal with at most six places', () => {
  assert.equal(parsePrice('0.15'), '0.15');
  assert.equal(parsePrice(' 3 '), '3');
  assert.equal(parsePrice('0'), '0');
  for (const bad of ['', '-1', '1e3', 'abc', '1.1234567', '1,5', '$2']) assert.equal(parsePrice(bad), null, bad);
});
