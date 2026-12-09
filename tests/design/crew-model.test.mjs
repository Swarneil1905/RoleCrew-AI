import assert from 'node:assert/strict';
import { test } from 'node:test';
import { cardFor, cardMark, crewSummary, curve, edgeLabel, fitView, libraryRow, loadCrew, newCrew, rulesText, runtimeChip, zoomBy } from '../../src/app/renderer/crew/crew-model.mjs';

test('a card shows the mark, runtime, access and worktree of its member', () => {
  const lead = cardFor({ agent: 'lead', access: 'write', worktree: 'main', runtime: 'codex' }, true);
  assert.deepEqual([lead.mark, lead.subtitle, lead.badges], ['codex', 'Codex · main agent', ['writes', 'worktree main']]);
  const cloud = cardFor({ agent: 'r', runtime: 'model', connection: 'anthropic', model: 'claude-x' }, false);
  assert.deepEqual([cloud.mark, cloud.subtitle, cloud.badges], ['anthropic', 'claude-x · Cloud model', ['read only', 'worktree main']]);
  assert.equal(cardMark({ agent: 'a' }), 'ollama');
  assert.equal(cardMark({ agent: 'a', runtime: 'acp' }), null);
});

test('edges say what flows: turns in a huddle, research to a reader, the diff to a reviewer, work to a writer (UI-42)', () => {
  assert.equal(edgeLabel('huddle', { agent: 'x' }), 'takes turns');
  assert.equal(edgeLabel('delegation', { agent: 'researcher', access: 'read' }), 'delegates research');
  assert.equal(edgeLabel('delegation', { agent: 'reviewer', access: 'read' }), 'reviews diff');
  assert.equal(edgeLabel('delegation', { agent: 'reviewer', access: 'write' }), 'delegates');
});

test('zoom moves in 10% steps between 50% and 200%, and Fit centres the crew at no more than 100% (UI-42)', () => {
  assert.equal(zoomBy(1, 1), 1.1);
  assert.equal(zoomBy(0.5, -1), 0.5);
  assert.equal(zoomBy(2, 1), 2);
  assert.equal(zoomBy(1.3, -1), 1.2);
  assert.deepEqual(fitView({ width: 400, height: 200 }, { width: 800, height: 600 }), { x: 200, y: 200, scale: 1 });
  assert.deepEqual(fitView({ width: 1600, height: 400 }, { width: 800, height: 600 }), { x: 0, y: 200, scale: 0.5 });
});

test('the rules strip follows the mode, rounds and token budget', () => {
  assert.match(rulesText({ mode: 'delegation', maxTokens: 16000 }), /Stop when the lead is done or 16,000 tokens/);
  assert.match(rulesText({ mode: 'huddle', maxRounds: 3 }), /Stop after 3 rounds\.$/);
  assert.match(rulesText({ mode: 'huddle' }), /Stop after 1 round\./);
});

test('a crew file loads into a YAML document and a bad one is refused with a reason', () => {
  assert.equal(newCrew().get('mode'), 'delegation');
  const doc = loadCrew({ yaml: 'name: c\nmode: delegation\nmain: {agent: a}\nsubagents: [{agent: b}]\n' });
  assert.equal(doc.getIn(['subagents', 0, 'agent']), 'b');
  assert.throws(() => loadCrew({ yaml: 'name: c\nmode: delegation\nmain: {agent: a}\n' }), /main agent and a list of subagents/);
});

test('a new crew opens with the default autonomy and crew budget from Settings', () => {
  const crew = newCrew({ autonomy: 'watch-only', crewBudget: 9000 });
  assert.equal(crew.get('autonomy'), 'watch-only');
  assert.equal(crew.get('maxTokens'), 9000);
  assert.equal(newCrew().get('maxTokens'), 16000);
  assert.equal(newCrew({ autonomy: 'approve-key-steps', crewBudget: null }).get('maxTokens'), 16000);
});

test('an edge is a curve from the bottom of one card to the top of the next, labelled at its middle (UI-43)', () => {
  assert.deepEqual(curve({ x: 380, y: 214 }, { x: 180, y: 360 }), { d: 'M 380 214 C 380 287, 180 287, 180 360', mid: { x: 280, y: 287 } });
});

test('the header strip states the mode, the writers and the run budget from the crew (UI-43)', () => {
  const crew = { mode: 'delegation', budgetUsd: 5, maxTokens: 16000, main: { agent: 'lead', access: 'write' }, subagents: [{ agent: 'r', access: 'read' }] };
  assert.deepEqual(crewSummary(crew), ['Delegation: lead decides who works next and hands off tasks.', 'One writer: lead', 'Run budget $5.00 or 16,000 tokens']);
  const huddle = { mode: 'huddle', maxTokens: 16000, main: { agent: 'a', access: 'write' }, subagents: [{ agent: 'b', access: 'write' }] };
  assert.deepEqual(crewSummary(huddle), ['Huddle: agents take turns on one thread.', 'Writers: a, b', 'Run budget 16,000 tokens']);
  assert.deepEqual(crewSummary({ mode: 'delegation', main: { agent: '' }, subagents: [] }).slice(0, 2),
    ['Delegation: the main agent decides who works next and hands off tasks.', 'No writer yet']);
});

test('a library chip says how the agent runs: API, Local or CLI', () => {
  assert.deepEqual([{ runtime: 'model' }, {}, { runtime: 'ollama' }, { runtime: 'codex' }, { runtime: 'acp' }].map(runtimeChip), ['API', 'Local', 'Local', 'CLI', 'CLI']);
});

test('a library row shows the agent file model for an agent outside the crew, and only guesses nothing', () => {
  const models = [{ connectionId: 'anthropic', modelId: 'claude-sonnet-5-5', location: 'cloud' }, { connectionId: 'ollama', modelId: 'qwen3:14b', location: 'local' }];
  assert.deepEqual(libraryRow(undefined, 'claude-sonnet-5-5', models), { mark: 'anthropic', chip: 'API', model: 'claude-sonnet-5-5' });
  assert.deepEqual(libraryRow(undefined, 'ollama:qwen3:14b', models), { mark: 'ollama', chip: 'Local', model: 'ollama:qwen3:14b' });
  assert.deepEqual(libraryRow(undefined, 'qwen3:14b', models), { mark: 'ollama', chip: 'Local', model: 'qwen3:14b' });
  assert.deepEqual(libraryRow(undefined, 'anthropic:future-model', models), { mark: 'anthropic', chip: 'API', model: 'anthropic:future-model' }, 'a known connection prefix decides, as a run reads it');
  const twice = [...models, { connectionId: 'other', modelId: 'claude-sonnet-5-5', location: 'cloud' }];
  assert.deepEqual(libraryRow(undefined, 'claude-sonnet-5-5', twice), { mark: null, chip: '', model: 'claude-sonnet-5-5' }, 'two connections offer it, so no provider is named');
  assert.deepEqual(libraryRow(undefined, 'mystery-1', models), { mark: null, chip: '', model: 'mystery-1' }, 'an unknown model shows its text alone');
  for (const none of [null, '', undefined, 'inherit']) assert.deepEqual(libraryRow(undefined, none, models), { mark: null, chip: '', model: '' });
  assert.deepEqual(libraryRow({ agent: 'a', runtime: 'codex', model: 'gpt-x' }, 'ignored', models), { mark: 'codex', chip: 'CLI', model: 'gpt-x' }, 'a crew member keeps its own values');
});
