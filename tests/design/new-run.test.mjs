import { test } from 'node:test';
import assert from 'node:assert/strict';
import { agentCost, agentKind, blockers, cloudApproval, costRange, crewCard, defaultBudget, defaultModel, effective, dataNote, modeLabel, money, readRecent, recipients, remember, singleCard, startParams } from '../../src/app/renderer/newrun/new-run-model.mjs';

const yaml = `name: mixed
description: Lead writes, Researcher reads.
mode: delegation
maxTokens: 20000
main: { agent: lead, runtime: model, connection: anthropic, model: claude-opus, access: write }
subagents:
  - { agent: researcher, runtime: ollama, model: qwen3, access: read }
  - { agent: reviewer, access: read }
  - { agent: coder, runtime: codex, access: read }
`;
const models = [
  { connectionId: 'anthropic', modelId: 'claude-opus', provider: 'Anthropic', location: 'cloud', inputPerMillion: '15', outputPerMillion: '75' },
  { connectionId: 'ollama', modelId: 'qwen3', provider: 'Ollama', location: 'local', inputPerMillion: null, outputPerMillion: null },
  { connectionId: 'openai', modelId: 'gpt-x', provider: 'OpenAI', location: 'cloud', inputPerMillion: null, outputPerMillion: null }
];
const providers = [{ id: 'anthropic', name: 'Anthropic', configured: true }, { id: 'ollama', name: 'Ollama', configured: true }, { id: 'openai', name: 'OpenAI', configured: false }];
const card = crewCard('mixed', { yaml });

test('a crew card lists members with their provider mark and model, main agent first', () => {
  assert.deepEqual(card.members.map(m => [m.agent, m.main, m.mark, m.value?.modelId]),
    [['lead', true, 'anthropic', 'claude-opus'], ['researcher', false, 'ollama', 'qwen3'], ['reviewer', false, 'ollama', undefined],
      ['coder', false, 'codex', undefined]]);
  assert.equal(card.description, 'Lead writes, Researcher reads.');
  assert.equal(card.mode, 'delegation');
  assert.equal(card.maxTokens, 20000);
});

test('a crew file that does not parse still gets a card with no members', () => {
  assert.deepEqual(crewCard('broken', { yaml: 'main: [' }).members, []);
});

test('members use their own model, then the run default', () => {
  const fallback = models[1];
  const rows = effective(card, {}, fallback, models);
  assert.deepEqual(rows.map(r => r.model.modelId), ['claude-opus', 'qwen3', 'qwen3', 'qwen3']);
  const overridden = effective(card, { reviewer: models[2] }, fallback, models);
  assert.equal(overridden[2].model.modelId, 'gpt-x');
  assert.equal(overridden[2].picked, true);
});

test('cost: local is free, cloud is a range, an unpriced cloud model is Price unknown', () => {
  const rows = effective(card, {}, models[1], models);
  const range = costRange(rows, card.maxTokens);
  assert.equal(range.kind, 'range');
  assert.ok(range.high > range.low && range.low > 0);
  assert.equal(costRange(effective(card, {}, models[1], models).filter(r => !['lead', 'coder'].includes(r.agent)), 1000).kind, 'local');
  const coderOnCloud = rows.map(r => r.agent === 'coder' ? { ...r, model: models[0] } : r);
  assert.equal(costRange(coderOnCloud, card.maxTokens).low, range.low, 'a CLI member adds no API cost');
  assert.equal(costRange(effective(card, { reviewer: models[2] }, models[1], models), card.maxTokens).kind, 'unknown');
  assert.equal(money(0.004), '<$0.01');
  assert.equal(money(0.314), '$0.31');
});

test('each agent row says its kind and access, and its own estimate on the footer pricing (UI-57)', () => {
  const rows = effective(card, { reviewer: models[2] }, models[1], models);
  assert.deepEqual(rows.map(agentKind), ['Main agent · writes', 'Subagent · read only', 'Subagent · read only', 'Subagent · read only']);
  const [lead, researcher, reviewer, coder] = rows.map(row => agentCost(row, card.maxTokens, rows.length));
  const footer = costRange(rows.slice(0, 1), card.maxTokens / rows.length);
  assert.equal(lead, `${money(footer.low)} to ${money(footer.high)}`);
  assert.deepEqual([researcher, reviewer, coder], ['Free, local', 'Price unknown', 'Billed by OpenAI']);
  // A fully priced crew: the rows add up to the footer.
  const priced = effective(card, {}, models[0], models).slice(0, 1);
  const sum = priced.map(row => agentCost(row, card.maxTokens, priced.length));
  const total = costRange(priced, card.maxTokens);
  assert.equal(sum[0], `${money(total.low)} to ${money(total.high)}`);
  assert.equal(costRange(rows.slice(3), card.maxTokens).kind, 'account');
  assert.equal(agentCost({ model: { ...models[0], inputPerMillion: '' } }, 1000, 1), 'Price unknown');
});

test('providers that receive data are the cloud ones and the provider behind each CLI agent, by name', () => {
  const rows = effective(card, {}, models[1], models);
  assert.deepEqual(recipients(rows, providers), ['Anthropic', 'OpenAI'], 'a Codex member sends data to OpenAI even on a local fallback model');
  assert.deepEqual(recipients(rows.slice(1, 3), providers), [], 'a local crew sends nothing');
  const withOpenAi = effective(card, { reviewer: models[2] }, models[1], models);
  assert.deepEqual(recipients(withOpenAi, providers), ['Anthropic', 'OpenAI'], 'OpenAI is named once, whether by an API model or by Codex');
  assert.deepEqual(recipients([{ agent: 'x', runtime: 'acp', model: models[1] }], providers), ['the ACP agent’s provider']);
  assert.equal(cloudApproval(recipients(rows, providers), true, ['Anthropic']).required, true, 'approving Anthropic does not cover the Codex member');
  assert.equal(cloudApproval(recipients(rows, providers), true, ['Anthropic', 'OpenAI']).required, false);
});

test('the footer names who gets the data and who bills it', () => {
  const rows = effective(card, {}, models[1], models);
  assert.equal(dataNote(rows, recipients(rows, providers)), 'Sent to Anthropic, OpenAI. API models are billed to your key and CLI agents to their own accounts.');
  const codexOnly = rows.slice(3);
  assert.equal(dataNote(codexOnly, recipients(codexOnly, providers)), 'Sent to OpenAI.');
  assert.deepEqual(recipients([{ agent: 'x', runtime: 'constructor', model: models[1] }], providers), [], 'a runtime named like an object property is not a CLI agent');
  assert.equal(dataNote(rows.slice(1, 3), []), 'Runs on this computer. Nothing is sent.');
});

test('a crew card names its mode the way the target does', () => {
  assert.deepEqual(['delegation', 'huddle', 'one agent', ''].map(modeLabel), ['Delegation', 'Huddle', 'Direct', '']);
});

test('a provider that is not set up blocks the run and names the member', () => {
  const rows = effective(card, { reviewer: models[2] }, models[1], models);
  assert.deepEqual(blockers(rows, providers, models[1]), [{ agent: 'reviewer', provider: 'openai', text: 'reviewer uses a provider that is not set up.' }]);
  assert.deepEqual(blockers(effective(card, {}, models[1], models), providers, models[1]), []);
  assert.equal(blockers(effective(singleCard, {}, null, models), providers, null)[0].text, 'Choose a model for agent.');
});

test('a model that cannot call tools blocks the run and says what to pick (QA-03)', () => {
  const plain = { connectionId: 'ollama', modelId: 'gemma3:4b', name: 'gemma3:4b', provider: 'Ollama', location: 'local', supportsTools: false };
  const rows = effective(singleCard, {}, plain, [...models, plain]);
  assert.deepEqual(blockers(rows, providers, plain), [{ agent: 'agent', text: 'gemma3:4b cannot use tools, so agent could not read the workspace. Pick a model with the Tools badge.' }]);
  // Unknown support (an older Ollama, a provider that does not say) does not block; a CLI member brings its own tools.
  const unknown = { ...plain, supportsTools: undefined };
  assert.deepEqual(blockers(effective(singleCard, {}, unknown, models), providers, unknown), []);
  assert.deepEqual(blockers(effective(card, { coder: plain }, models[1], [...models, plain]), providers, models[1]), []);
});

test('the first default model is one that can call tools', () => {
  const plain = { connectionId: 'ollama', modelId: 'gemma3:4b', supportsTools: false, enabled: true };
  const tooled = { connectionId: 'ollama', modelId: 'qwen3:8b', supportsTools: true, enabled: true };
  assert.equal(defaultModel([plain, tooled]), tooled);
  assert.equal(defaultModel([plain]), plain);
  assert.equal(defaultModel([{ ...tooled, enabled: false }, { connectionId: 'openai', modelId: 'x', supportsTools: true }]), null);
});

test('the start request carries the lead model and every resolved crew model, never typed text', () => {
  const picked = { reviewer: models[2] };
  const rows = effective(card, picked, models[1], models);
  assert.deepEqual(startParams({ card, rows, fallback: models[1], goal: ' fix it ', workspace: ' C:\work ', picked }), {
    crewId: 'anthropic:claude-opus', crewFile: 'mixed', workspaceId: 'C:\work', goal: 'fix it', connectionId: 'anthropic', model: 'claude-opus',
    overrides: [{ agentId: 'lead', connectionId: 'anthropic', model: 'claude-opus' },
      { agentId: 'researcher', connectionId: 'ollama', model: 'qwen3' }, { agentId: 'reviewer', connectionId: 'openai', model: 'gpt-x' }] });
  const single = effective(singleCard, {}, models[1], models);
  assert.deepEqual(startParams({ card: singleCard, rows: single, fallback: models[1], goal: 'g', workspace: 'w', picked: {} }),
    { crewId: 'ollama:qwen3', workspaceId: 'w', goal: 'g', connectionId: 'ollama', model: 'qwen3' });
});

test('recent workspaces keep five, newest first, without duplicates, and ignore bad storage', () => {
  assert.deepEqual(remember(['a', 'b', 'c', 'd', 'e'], 'c'), ['c', 'a', 'b', 'd', 'e']);
  assert.equal(remember(['a', 'b', 'c', 'd', 'e'], 'z').length, 5);
  assert.deepEqual(readRecent({ getItem: () => '{"x":1}' }), []);
  assert.deepEqual(readRecent({ getItem: () => 'nope' }), []);
  assert.deepEqual(readRecent({ getItem: () => '["a",3,"b"]' }), ['a', 'b']);
});

test('a run that sends data off this computer waits for one approval, unless the setting is off', () => {
  assert.deepEqual(cloudApproval(['Anthropic'], true, []), { required: true, text: 'Send this run’s data to Anthropic' });
  assert.equal(cloudApproval(['Anthropic', 'OpenAI'], true, []).text, 'Send this run’s data to Anthropic and OpenAI');
  assert.equal(cloudApproval(['Anthropic'], true, ['Anthropic']).required, false);
  assert.equal(cloudApproval(['Anthropic', 'OpenAI'], true, ['Anthropic']).required, true, 'a new provider needs its own approval');
  assert.equal(cloudApproval(['Anthropic'], false, []).required, false);
  assert.equal(cloudApproval([], true, []).required, false);
});

test('the default run budget caps a new run, under the crew file limit when the crew sets one', () => {
  assert.equal(defaultBudget(singleCard, null), undefined);
  assert.deepEqual(defaultBudget(singleCard, 500), { maxTokens: 500, maxUsd: '0' });
  const capped = crewCard('mixed', { yaml });
  assert.equal(capped.limit, 20000);
  assert.deepEqual(defaultBudget(capped, 50000), { maxTokens: 20000, maxUsd: '0' });
  assert.deepEqual(defaultBudget(capped, 500), { maxTokens: 500, maxUsd: '0' });
  const open = crewCard('open', { yaml: yaml.replace(/maxTokens: 20000\r?\n/, '') });
  assert.ok(open.members.length > 0, 'the crew without a limit still parses');
  assert.equal(open.limit, null);
});
