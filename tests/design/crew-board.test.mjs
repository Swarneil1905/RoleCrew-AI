import { test } from 'node:test';
import assert from 'node:assert/strict';
import { boardList, nodesFor, playback, geometry, ownerFor } from '../../src/app/renderer/crew/board-model.mjs';

const crew = { main: { agent: 'writer', instructions: 'Draft a plan.', access: 'write', model: 'local' },
  subagents: [{ agent: 'reviewer' }, { agent: 'skeptic' }] };
const nodes = nodesFor(crew, 'default');

test('list keeps custom and malformed files reachable, with counts from the crew', () => {
  const rows = boardList([{ crewId: 'odd', yaml: 'bad' }, { crewId: 'bug-fix', yaml: JSON.stringify({ ...crew, name: 'bug-fix', mode: 'huddle' }) }]);
  assert.deepEqual(rows.map(row => [row.id, row.name, row.detail]), [['bug-fix', 'Bug fix', 'Huddle · 3 agents'], ['odd', 'odd', 'Check crew file']]);
});

test('a malformed model cannot reach the inspector as an object', () => {
  const main = { agent: 'writer', model: { invalid: true } };
  const yaml = JSON.stringify({ ...crew, main, name: 'broken', mode: 'huddle' });
  assert.equal(boardList([{ crewId: 'broken', yaml }])[0].detail, 'Check crew file');
});

test('graph uses the saved instructions, access, model and role', () => {
  assert.deepEqual(nodes.map(n => n.type), ['Lead', 'Reviewer', 'Challenger']);
  assert.equal(nodes[0].body, 'Draft a plan.');
  assert.deepEqual(nodes[0].tags, ['local', 'writes files']);
  assert.deepEqual(nodes[1].tags, ['default', 'read only']);
});

test('the crew model overrides the agent file which overrides the default', () => {
  const saved = { writer: 'ignored', reviewer: 'ollama:custom', skeptic: 'inherit' };
  assert.deepEqual(nodesFor(crew, 'default', saved, ['ollama']).map(n => n.model), ['local', 'custom', 'default']);
});

test('playback reveals only returned agents in rehearsal order, with no status before a test', () => {
  assert.deepEqual(playback(nodes, null, 3).ready, []);
  const result = ['writer', 'skeptic', 'reviewer'];
  const replay = playback(nodes, result, 2);
  assert.deepEqual(replay.steps, ['Setup', 'Lead', 'Challenger', 'Reviewer', 'Passed']);
  assert.equal(replay.current, 'skeptic');
  assert.deepEqual(replay.ready, ['writer', 'skeptic']);
  assert.equal(playback(nodes, result, 4).current, undefined);
  assert.deepEqual(playback(nodes, result, 4).ready, result);
});

test('watch-only crews never promise approval stops', () => {
  assert.equal(ownerFor('watch-only').type, 'Observer');
  assert.equal(ownerFor('watch-only').connection, 'Shares progress');
  assert.match(ownerFor().body, /first edit/);
  assert.equal(ownerFor('approve-everything').type, 'Approver');
});

test('board locates the two worker ports and grows for larger crews', () => {
  const normal = geometry(2);
  assert.deepEqual(normal.cards.map(c => c.top), [262, 232, 126, 384]);
  assert.equal(geometry(1).cards.length, 3);
  const many = geometry(64);
  assert.ok(many.height > many.cards.at(-1).top + 180);
  assert.equal(new Set(many.cards.slice(2).map(c => c.top)).size, 64);
});
