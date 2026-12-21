import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { weekly, choices, previewRows, approvalText } from '../../src/app/renderer/newrun/launch-model.mjs';
import { startParams, blockers, singleCard, crewCard, effective } from '../../src/app/renderer/newrun/new-run-model.mjs';

test('weekly totals count runs once and keep missing charges unknown', () => {
  const date = day => new Date(2026, 10, day, 12);
  const row = (day, spentUsd) => ({ createdAt: date(day).toISOString(), spentUsd });
  const runs = [row(22, '2'), row(23, '0'), row(25, '0.10'), row(26, '0.20')];
  assert.deepEqual(weekly(runs, date(28)), { count: 3, delta: 2, spend: '$0.30' });
  assert.equal(weekly([...runs, row(28, null)], date(28)).spend, 'Unknown');
  assert.equal(weekly([{ ...row(22, '4'), updatedAt: date(24).toISOString() }], date(28)).spend, 'Unknown');
  assert.equal(weekly([], date(28)).spend, '$0.00');
});

test('three featured choices retain the selected custom crew and single agent', () => {
  const cards = ['other', 'bug-fix', 'analyst-debate', 'writer-critic'].map(id => ({ id }));
  assert.deepEqual(choices(cards, '').map(c => c.id), ['bug-fix', '', 'analyst-debate']);
  assert.ok(choices(cards, 'other').some(c => c.id === 'other'));
  assert.deepEqual(choices([], ''), [singleCard]);
});

test('preview lists the typed goal, actual model destinations and folder without starting a run', () => {
  const model = { modelId: 'local', connectionId: 'ollama', name: 'local' };
  const rows = [{ agent: 'helper', model }];
  const values = previewRows({ goal: 'Write a brief', workspace: '', rows });
  assert.deepEqual(values, [['Goal', 'Write a brief'], ['Workspace', 'No folder'], ['helper', 'ollama · local']]);
  assert.equal(approvalText(false, singleCard), 'Model calls');
  assert.equal(approvalText(true, { id: 'read', members: [{ writer: false }] }), 'Model calls');
  assert.equal(approvalText(true, singleCard), 'Model calls and edits');
  assert.equal(approvalText(true, { id: 'watch', members: [{ writer: true }] }), 'Model calls and edits');
});

test('inherited and saved agent models stay pinned to their preview even when the lead changes providers', () => {
  const local = { connectionId: 'ollama', modelId: 'qwen3:8b' };
  const cloud = { connectionId: 'openai', modelId: 'gpt-x' };
  const yaml = 'name: custom\nmode: delegation\nmain: {agent: author}\nsubagents: [{agent: critic}, {agent: editor}]';
  const card = crewCard('custom', { yaml }, { critic: 'openai:gpt-x' }, ['ollama', 'openai']);
  const picked = { author: cloud };
  const rows = effective(card, picked, local, [local, cloud]);
  assert.deepEqual(rows.map(row => row.model), [cloud, cloud, local]);
  const body = startParams({ card, rows, fallback: local, picked, goal: 'Review', workspace: '' });
  assert.deepEqual(body.overrides.map(row => row.model), ['gpt-x', 'gpt-x', 'qwen3:8b']);
});

test('the protocol accepts a model for the lead and all 64 allowed workers', () => {
  const schema = JSON.parse(readFileSync(new URL('../../schema/protocol.schema.json', import.meta.url), 'utf8'));
  const model = { connectionId: 'ollama', modelId: 'local' };
  const rows = Array.from({ length: 65 }, (_, i) => ({ agent: 'member-' + i, main: !i, model }));
  const body = startParams({ card: { id: 'large' }, rows, goal: 'Review', workspace: '' });
  assert.equal(body.overrides.length, 65);
  assert.equal(schema.$defs.StartRun.properties.overrides.anyOf[0].maxItems, body.overrides.length);
});

test('a text-only run uses the no-folder workspace and does not require file tools', () => {
  const fallback = { connectionId: 'ollama', modelId: 'small', supportsTools: false };
  const rows = [{ main: true, model: fallback, agent: 'assistant' }];
  assert.equal(blockers(rows, [], fallback).length, 1);
  assert.deepEqual(blockers(rows, [], fallback, false), []);
  assert.equal(blockers(rows, [], fallback, false, true).length, 1);
  const body = startParams({ card: singleCard, rows, fallback, goal: 'A haiku', workspace: '', picked: {} });
  assert.equal(body.workspaceId, 'rolecrew:text-only');
});
