import { test } from 'node:test';
import assert from 'node:assert/strict';
import { crewCard, defaultNote, describeCrew, effective, folderBadge, folderNote, rowValue, shortPath } from '../../src/app/renderer/newrun/new-run-model.mjs';

// QA-09: the card shows the folder name, a shortened path and the branch.
test('a long path is shortened to the folder its parent sits in, with the home folder as ~', () => {
  assert.equal(shortPath('C:\\Users\\Swarneil Pradhan\\Projects\\RoleCrew AI', 'C:\\Users\\Swarneil Pradhan'), '~\\Projects');
  assert.equal(shortPath('C:\\Users\\Swarneil Pradhan\\Downloads\\site\\repo', 'C:\\Users\\Swarneil Pradhan'), '~\\…\\site');
  assert.equal(shortPath('D:\\Work\\deep\\nested\\ledger'), 'D:\\…\\nested');
  assert.equal(shortPath('D:\\ledger'), 'D:\\');
  assert.equal(shortPath('/home/sam/code/app', '/home/sam'), '~/code');
});

test('picking a folder says right away what kind of folder it is, and offers a repository one level down', () => {
  assert.deepEqual(folderNote(undefined), { kind: 'checking', text: 'Checking the folder…', ready: false });
  assert.deepEqual(folderNote({ isRepository: true, branch: 'main' }), { kind: 'repo', text: '', ready: true });
  const empty = folderNote({ isRepository: true, branch: null });
  assert.equal(empty.ready, true);
  // QA-10: a plain folder starts a run on a private copy, and the note says how changes come back.
  const plain = folderNote({ isRepository: false, branch: null, nestedRepository: null });
  assert.equal(plain.ready, true);
  assert.equal(plain.text, 'Not a git repository. The crew works on a private copy. Accept copies its changes back and keeps a backup of each file it replaces.');
  const wrapper = folderNote({ isRepository: false, nestedRepository: 'C:\\Downloads\\Birthday-Surprise-Website\\site' });
  assert.equal(wrapper.nested, 'C:\\Downloads\\Birthday-Surprise-Website\\site');
  assert.equal(wrapper.ready, true);
  assert.match(wrapper.text, /“site” inside it is one/);
  assert.deepEqual(folderNote({ error: 'That folder does not exist.' }), { kind: 'error', text: 'That folder does not exist.', ready: false, retry: false });
});

// QA-09: a crew card without a description gets one from its agents.
test('a crew with no description is described by who writes and who reads', () => {
  const card = crewCard('work-crew', { yaml: `name: work-crew
mode: delegation
main: { agent: lead, access: write }
subagents:
  - { agent: market_researcher, access: read }
  - { agent: reviewer, access: read }
` });
  assert.equal(describeCrew(card), 'Lead writes. Market researcher and Reviewer read.');
  assert.equal(describeCrew({ ...card, description: 'Given.' }), 'Given.');
  assert.equal(describeCrew({ members: [{ agent: 'solo', main: true, writer: false }], description: '' }), 'Solo reads.');
  assert.equal(describeCrew({ members: [], description: '' }), '');
});

// QA-09: one row per agent, each showing its model; a blank agent shows the run default, marked as such.
test('an agent with no model of its own shows the run default in its own row', () => {
  const models = [{ connectionId: 'ollama', modelId: 'qwen3:8b', name: 'qwen3:8b', location: 'local' }];
  const card = crewCard('bug-fix', { yaml: 'name: bug-fix\nmode: delegation\nmain: { agent: lead, access: write }\nsubagents:\n  - { agent: reviewer, access: read }\n' });
  const rows = effective(card, {}, models[0], models);
  assert.deepEqual(rows.map(row => rowValue(row, models[0])), [
    { value: { connectionId: 'ollama', modelId: 'qwen3:8b' }, isDefault: true },
    { value: { connectionId: 'ollama', modelId: 'qwen3:8b' }, isDefault: true }]);
  const own = effective(card, { reviewer: models[0] }, models[0], models);
  assert.equal(rowValue(own[1], models[0]).isDefault, false);
  assert.deepEqual(rowValue(rows[0], null), { value: null, isDefault: false });
  assert.equal(defaultNote(rows, models[0]), 'Every agent uses qwen3:8b, the run default. Pick a model in a row to change it for this run.');
  assert.equal(defaultNote(own, models[0]), 'lead uses qwen3:8b, the run default. Pick a model in a row to change it for this run.');
});

// QA-14: a check that times out is not "Not found", and says how to try again.
test('a folder check that fails says why in plain words and can be retried', () => {
  const missing = folderNote({ error: 'That folder does not exist.' });
  assert.deepEqual([missing.kind, missing.retry, folderBadge({ error: 'That folder does not exist.' })], ['error', false, 'Not found']);
  const slow = folderNote({ error: 'RPC request timed out.' });
  assert.equal(slow.text, 'Couldn’t check this folder in time.');
  assert.equal(slow.retry, true);
  assert.equal(folderBadge({ error: 'RPC request timed out.' }), 'Couldn’t check');
  assert.deepEqual([folderBadge(undefined), folderBadge({ isRepository: true, branch: 'main' }), folderBadge({ isRepository: true, branch: null }),
    folderBadge({ isRepository: false })], ['Checking…', 'main', 'No commits yet', 'Plain folder']);
});
