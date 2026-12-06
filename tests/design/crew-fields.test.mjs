import assert from 'node:assert/strict';
import { test } from 'node:test';
import { checksFromText, fieldIssues, issueAgent, modelPatch, numberValue, pickerValue, providersFor } from '../../src/app/renderer/crew/crew-fields.mjs';

const data = { main: { agent: 'lead' }, subagents: [{ agent: 'reviewer' }] };
const issues = [{ path: '/main/budgetUsd', message: 'm1', fix: 'f1' }, { path: '/subagents/0/access', message: 'm2', fix: 'f2' }, { path: '/checks', message: 'm3', fix: 'f3' }];

test('an issue lands on the field its path names, and the summary can find its agent', () => {
  assert.deepEqual(fieldIssues(issues, ['main'], 'budgetUsd').map(i => i.message), ['m1']);
  assert.deepEqual(fieldIssues(issues, ['subagents', 0], 'access').map(i => i.message), ['m2']);
  assert.deepEqual(fieldIssues(issues, [], 'checks').map(i => i.message), ['m3']);
  assert.equal(fieldIssues(issues, ['main'], 'access').length, 0);
  assert.deepEqual(issues.map(i => issueAgent(i, data)), ['lead', 'reviewer', null]);
});

test('choosing a model writes the runtime, connection and model the core expects', () => {
  assert.deepEqual(modelPatch({ connectionId: 'ollama', modelId: 'llama3.2:3b' }), { runtime: 'ollama', connection: undefined, model: 'llama3.2:3b' });
  assert.deepEqual(modelPatch({ connectionId: 'openai', modelId: 'gpt-4o-mini' }), { runtime: 'model', connection: 'openai', model: 'gpt-4o-mini' });
  assert.deepEqual(pickerValue({ runtime: 'ollama', model: 'llama3.2:3b' }), { connectionId: 'ollama', modelId: 'llama3.2:3b' });
  assert.deepEqual(pickerValue({ runtime: 'model', connection: 'openai', model: 'gpt-4o-mini' }), { connectionId: 'openai', modelId: 'gpt-4o-mini' });
  assert.equal(pickerValue({ agent: 'a' }), null);
});

test('providers are configured when local, or when a cloud connection holds a key', () => {
  const list = providersFor([{ connectionId: 'ollama', credentialStored: false }, { connectionId: 'openai', credentialStored: true }, { connectionId: 'kimi', credentialStored: false }]);
  assert.deepEqual(list.filter(p => p.configured).map(p => p.id), ['ollama', 'openai']);
});

test('number boxes: blank removes the value, bad text is ignored, integers stay whole', () => {
  assert.equal(numberValue('  '), undefined);
  assert.equal(numberValue('2.5'), 2.5);
  assert.equal(numberValue('2.5', true), null);
  assert.equal(numberValue('-1'), null);
  assert.equal(numberValue('abc'), null);
});

test('checks are one command per line with blanks dropped', () => {
  assert.deepEqual(checksFromText(' dotnet test \n\nnpm run lint\n'), ['dotnet test', 'npm run lint']);
});
