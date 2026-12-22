import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);
const { pickModel, assess, approveParams, table } = require('../../scripts/smoke-real-run.cjs');

const model = (modelId, supportsTools, location = 'local') => ({ modelId, name: modelId, connectionId: 'c', provider: 'ollama', location, supportsTools });

test('the smoke run picks the smallest local model that can use tools', () => {
  const models = [model('qwen3:8b', true), model('gemma3:4b', false), model('llama3.2:3b', true), model('gpt-5', true, 'cloud'), model('mystery', null)];
  assert.equal(pickModel(models).modelId, 'llama3.2:3b');
  assert.equal(pickModel(models, 'qwen3:8b').modelId, 'qwen3:8b');
  assert.equal(pickModel([model('gemma3:4b', false)]), undefined);
  assert.throws(() => pickModel(models, 'gemma3:4b'), /cannot use tools/);
});

test('a run passes only when a tool call finished, changes were proposed and it ended with a reason in time', () => {
  const events = [{ type: 'tool.started', attributes: { name: 'read_file' } }, { type: 'tool.completed', attributes: { name: 'read_file', ok: 'True' } },
    { type: 'rolecrew.workspace.diff_updated', attributes: {} }];
  const run = { state: 'completed', endReason: 'crew_finished' };
  assert.deepEqual(assess(events, run, 120000).map(row => row.ok), [true, true, true, true]);
  const failed = assess([{ type: 'tool.completed', attributes: { ok: 'False' } }], { state: 'running', endReason: null }, 700000);
  assert.deepEqual(failed.map(row => row.ok), [false, false, false, false]);
  assert.match(failed[2].detail, /still running/);
  assert.match(failed[3].detail, /11m 40s/);
});

test('Bug fix must finish without a budget stop and include a real reviewer reply', () => {
  const events = [{ type: 'tool.completed', attributes: { ok: 'true' } }, { type: 'rolecrew.workspace.diff_updated' }];
  const pass = (endReason, messages) => assess(events, { state: 'completed', endReason }, 1000, 'bug-fix', messages).every(row => row.ok);
  const review = [{ actor: 'patch-reviewer', text: 'Approve.' }];
  assert.equal(pass('budget', review), false);
  assert.equal(pass('round_limit', [{ actor: 'patch-author', text: 'Done.' }]), false);
  assert.equal(pass('crew_finished', [{ actor: 'patch-reviewer', text: '  ' }]), false);
  assert.equal(pass('crew_finished', review), true);
});

test('dispatch approvals carry the consent scope from their preview; other approvals do not', () => {
  const previews = new Map([['p1', 'scope-1']]);
  assert.deepEqual(approveParams({ approvalId: 'p1' }, previews), { approvalId: 'p1', decision: 'approve', consentScope: 'scope-1' });
  assert.deepEqual(approveParams({ approvalId: 'w1', previewId: 'p1' }, previews), { approvalId: 'w1', decision: 'approve' });
});

test('the result table lines up and ends with an overall verdict', () => {
  const text = table([{ run: 'Single agent', checks: [{ check: 'Tool call finished', ok: true, detail: 'read_file' }] },
    { run: 'Bug fix', checks: [{ check: 'Tool call finished', ok: false, detail: 'none' }] }]);
  const lines = text.split('\n');
  assert.deepEqual(lines.slice(1, 3).map(line => line.indexOf('Tool call')), [lines[0].indexOf('Check'), lines[0].indexOf('Check')]);
  assert.deepEqual(lines.slice(1, 3).map(line => line.search(/PASS|FAIL/)), [lines[0].indexOf('Result'), lines[0].indexOf('Result')]);
  assert.match(text, /PASS/);
  assert.match(lines.at(-1), /^Smoke run: FAIL/);
});
