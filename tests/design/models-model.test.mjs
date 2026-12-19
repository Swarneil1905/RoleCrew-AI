import assert from 'node:assert/strict';
import { test } from 'node:test';
import { providerCatalog, providerStatus, keyNote, cloudNotice, filterModels, contextLabel, priceLabel, parsePrice, testLine, crewsUsing, removeQuestion, checkedLabel, checkLine } from '../../src/app/renderer/models/models-model.mjs';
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
  assert.deepEqual(priceLabel(model()), { input: '$0.15', output: '$0.60', text: '$0.15 / $0.60', source: 'Bundled table, as of 2026-11-01', known: true });
  assert.equal(priceLabel(model({ priceSource: 'user', priceAsOf: null })).source, 'Set by you');
  assert.equal(priceLabel(model({ priceSource: 'provider_api' })).source, 'From the provider');
  assert.equal(priceLabel(model({ location: 'local', priceSource: 'local', inputPerMillion: '0', outputPerMillion: '0' })).source, 'Free, runs locally');
  // QA-13: a local model reads Free, local in the table, as in the picker, never "$0 / $0".
  const local = priceLabel(model({ location: 'local', priceSource: 'local', inputPerMillion: '0', outputPerMillion: '0' }));
  assert.equal(local.text, 'Free, local');
  assert.equal(local.known, true, 'a free local model is never offered Set price');
  assert.equal(priceLabel(model()).text, '$0.15 / $0.60');
  assert.equal(priceLabel(model({ inputPerMillion: null, outputPerMillion: null })).text, 'Price unknown');
  assert.deepEqual(priceLabel(model({ inputPerMillion: null, outputPerMillion: null, priceSource: 'unknown' })),
    { input: 'Price unknown', output: 'Price unknown', text: 'Price unknown', source: 'No price yet', known: false });
});

test('a user price is a non-negative decimal with at most six places', () => {
  assert.equal(parsePrice('0.15'), '0.15');
  assert.equal(parsePrice(' 3 '), '3');
  assert.equal(parsePrice('0'), '0');
  for (const bad of ['', '-1', '1e3', 'abc', '1.1234567', '1,5', '$2']) assert.equal(parsePrice(bad), null, bad);
});

test('the connection test line covers untested, testing, connected and failed (UI-45)', () => {
  assert.equal(testLine(false, null), 'Not tested in this session');
  assert.equal(testLine(true, null), 'Testing…');
  assert.equal(testLine(true, { reachable: true, modelCount: 2 }), 'Testing…', 'a retest does not show the old result');
  assert.equal(testLine(false, { reachable: true, modelCount: 2, ms: 420 }), 'Connected in 420 ms. 2 models.');
  assert.equal(testLine(false, { reachable: true, modelCount: 1 }), 'Connected. 1 model.');
  // QA-13: a kept check says when it ran, so a result from the status bar's check is not mistaken for a fresh one.
  const now = Date.parse('2026-12-19T10:03:30Z');
  assert.equal(testLine(false, { reachable: true, modelCount: 4, checkedAt: '2026-12-19T10:00:00Z' }, now), 'Connected. 4 models. Checked 3 minutes ago.');
  assert.equal(testLine(false, { reachable: false, message: 'Ollama is not running.', checkedAt: '2026-12-19T10:03:00Z' }, now),
    'Ollama is not running. Checked just now.');
  assert.equal(testLine(false, { reachable: false, message: 'OpenAI rejected the key. Replace it in Models.' }), 'OpenAI rejected the key. Replace it in Models.');
});

test('removing a provider names the saved crews that use it (UI-45)', () => {
  const crew = (name, member) => ({ crewId: name, yaml: `name: ${name}\nmode: huddle\nmain: { agent: a${member} }\nsubagents: []\n` });
  const crews = [crew('review', ', runtime: model, connection: openai'), crew('local', ''), { crewId: 'broken', yaml: ': nope' }];
  assert.deepEqual(crewsUsing('openai', crews), { names: ['review'], unread: ['broken'] });
  // The core also takes the connection from the agent file's "connection:model" when the crew sets none.
  const bound = [{ agentId: 'a', model: 'openai:gpt-4o-mini' }];
  assert.deepEqual(crewsUsing('openai', [crew('from-agent', '')], bound).names, ['from-agent']);
  assert.deepEqual(crewsUsing('openai', [crew('pinned', ', runtime: ollama'), crew('cli', ', runtime: codex')], bound).names, []);
  assert.equal(removeQuestion('OpenAI', { names: ['review'], unread: [] }), 'Remove OpenAI and its saved key? Crews that use it: review.');
  assert.equal(removeQuestion('OpenAI', { names: [], unread: [] }), 'Remove OpenAI and its saved key? No crew uses it.');
  assert.equal(removeQuestion('OpenAI', { names: [], unread: ['broken'] }), 'Remove OpenAI and its saved key? Couldn’t read these crews to check: broken.');
  assert.equal(removeQuestion('OpenAI', null), 'Remove OpenAI and its saved key? Couldn’t check which crews use it.');
});

test('a cached check says how old it is (UI-46)', () => {
  const now = Date.parse('2026-12-12T10:00:00Z');
  const ago = seconds => checkedLabel(new Date(now - seconds * 1000).toISOString(), now);
  assert.equal(checkedLabel(null, now), '');
  assert.equal(ago(20), 'Checked just now');
  assert.equal(ago(60), 'Checked 1 minute ago');
  assert.equal(ago(5 * 60 + 40), 'Checked 5 minutes ago');
  assert.equal(ago(3 * 3600), 'Checked 3 hours ago');
  assert.equal(ago(2 * 86400), 'Checked 2 days ago');
  assert.equal(checkLine(new Date(now - 300000).toISOString(), true, now), 'Checked 5 minutes ago · Refreshing…');
  assert.equal(checkLine(null, true), 'Refreshing…');
  assert.equal(checkLine(null, false), '');
  assert.equal(ago(-30), 'Checked just now', 'a clock a little behind the core does not show a negative age');
});
