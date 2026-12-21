import test from 'node:test';
import assert from 'node:assert/strict';
import { reviewLabel, reusable, inboxRow, reviewAge } from '../../src/app/renderer/review-model.mjs';

test('titles use the affected file name, count or exact operation', () => {
  assert.equal(reviewLabel({ kind: 'write', files: ['src/X.cs'] }).title, 'Edit X.cs');
  assert.equal(reviewLabel({ kind: 'write', files: ['a', 'b'] }).title, 'Edit 2 files');
  assert.equal(reviewLabel({ kind: 'ask_human', detail: 'Which year?' }).kind, 'Question');
  assert.equal(reviewLabel({ kind: 'command', detail: 'Run tests' }).title, 'Run tests');
  assert.equal(reviewLabel({ kind: 'command' }).kind, 'Command');
  assert.equal(reviewLabel({ kind: 'write', files: [], detail: 'Save' }).title, 'Save');
});

test('only a waiting model dispatch bound to its consent preview can offer a crew rule', () => {
  const item = { approvalId: 'one', previewId: 'one', kind: 'every_step', savableRuleId: 'secret-id' };
  const preview = { previewId: 'one', consentScope: 'scope', packet: 'Exact instruction' };
  assert.ok(reusable(inboxRow(item, preview)));
  for (const change of [{ kind: 'write' }, { kind: 'command' }, { decision: 'approve' }, { approvalId: 'other' }, { savableRuleId: null }]) {
    assert.ok(!reusable(inboxRow({ ...item, ...change }, preview)));
  }
  assert.ok(!reusable(inboxRow(item, { ...preview, consentScope: null })));
});

test('Codex requests name the operation without losing the original request', () => {
  const raw = JSON.stringify({ threadId: 'private-id', itemId: 'x', command: 'echo hello', cwd: 'C:/project', reason: 'Check output' });
  const command = reviewLabel({ kind: 'command', detail: raw });
  assert.equal(command.title, 'Run echo hello');
  assert.equal(command.summary, 'Run echo hello\nFolder: C:/project\nCheck output');
  assert.equal(command.original, raw);
  const file = reviewLabel({ kind: 'write', files: ['src/a'], detail: raw });
  assert.equal(file.summary, 'Edit a\nFolder: C:/project\nCheck output');
  assert.equal(reviewLabel({ kind: 'command', detail: '{bad' }).summary, '{bad');
  assert.equal(reviewLabel({ kind: 'every_step', approvalId: 'a', previewId: 'b' }).kind, 'Agent step');
});

test('decision age follows the recorded decision, not the request', () => {
  const now = new Date('2026-11-28T06:02:30Z');
  const item = { requestedAt: '2026-11-28T06:00:05Z' };
  assert.deepEqual(reviewAge(item, now), ['2m', '2 minutes ago']);
  assert.deepEqual(reviewAge({ ...item, decidedAt: '2026-11-28T06:01:15Z' }, now), ['1m', '1 minute ago']);
});
