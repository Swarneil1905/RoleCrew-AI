import assert from 'node:assert/strict';
import { test } from 'node:test';
import { cardFor, cardMark, edgeLabel, loadCrew, newCrew, rulesText } from '../../src/app/renderer/crew/crew-model.mjs';

test('a card shows the mark, runtime, access and worktree of its member', () => {
  const lead = cardFor({ agent: 'lead', access: 'write', worktree: 'main', runtime: 'codex' }, true);
  assert.deepEqual([lead.mark, lead.subtitle, lead.badges], ['codex', 'Codex · main agent', ['writes', 'worktree main']]);
  const cloud = cardFor({ agent: 'r', runtime: 'model', connection: 'anthropic', model: 'claude-x' }, false);
  assert.deepEqual([cloud.mark, cloud.subtitle, cloud.badges], ['anthropic', 'claude-x · Cloud model', ['read only', 'worktree main']]);
  assert.equal(cardMark({ agent: 'a' }), 'ollama');
  assert.equal(cardMark({ agent: 'a', runtime: 'acp' }), null);
});

test('edges say huddle in a huddle, and a read-only reviewer reviews the diff', () => {
  assert.equal(edgeLabel('huddle', { agent: 'x' }), 'huddle');
  assert.equal(edgeLabel('delegation', { agent: 'researcher', access: 'read' }), 'delegates');
  assert.equal(edgeLabel('delegation', { agent: 'reviewer', access: 'read' }), 'reviews diff');
  assert.equal(edgeLabel('delegation', { agent: 'reviewer', access: 'write' }), 'delegates');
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
