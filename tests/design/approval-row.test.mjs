import test from 'node:test';
import assert from 'node:assert/strict';
import { ThreadHistory } from '../../src/app/renderer/thread-model.mjs';
import { clearDraft, readDraft, saveDraft } from '../../src/app/renderer/approval-drafts.mjs';

test('dispatch, action and recorded decision stay correlated through history replay', () => {
  const history = new ThreadHistory();
  let seq = 0;
  function record(type, payload) {
    history.append([{ type, payload, seq: ++seq, at: '2026-11-27T10:00:00Z', actor: { kind: 'system' } }]);
  }
  const preview = { previewId: 'dispatch', agentId: 'Research', provider: 'ollama', model: 'local',
    packet: 'Line one\r\n  line two', consentScope: 'scope-1', estUsd: '0' };
  record('rolecrew.dispatch.previewed', preview);
  record('rolecrew.approval.requested', { approvalId: 'dispatch', previewId: 'dispatch', agentId: 'Research',
    detail: 'Send packet', files: [], rule: 'Review first', savableRuleId: 'rule-1' });
  assert.equal(history.visible('Needs you').length, 1);
  record('rolecrew.approval.decided', { approvalId: 'dispatch', decision: 'approve' });
  record('rolecrew.approval.requested', { approvalId: 'write', turnId: 't', agentId: 'Builder', previewId: 'dispatch',
    detail: 'Update report', files: ['out/report.csv'], rule: 'Review writes' });
  const [write] = history.visible('Needs you');
  assert.equal(write.actor, 'Builder');
  assert.equal(write.preview.packet, preview.packet);
  assert.deepEqual(write.request.files, ['out/report.csv']);
  assert.equal(write.approvalId, 'write');
  record('rolecrew.approval.decided', { approvalId: 'write', decision: 'reject', note: 'Use the draft directory' });
  assert.equal(history.visible('Needs you').length, 0);
  assert.equal(write.note, 'Use the draft directory');
  assert.equal(history.visible('Decisions').length, 2);
  record('rolecrew.approval.requested', { approvalId: 'paused-op', previewId: 'dispatch', turnId: 't2', detail: 'Change a file' });
  record('run.state_changed', { from: 'running', to: 'paused', reason: 'Owner paused the run' });
  assert.equal(history.visible('Needs you').length, 0, 'Paused operations cannot be approved from replay');
});


test('unsent approval drafts are kept per run and approval and dropped when cleared', () => {
  const note = 'Keep the earlier rounding.\n  Then rerun.';
  saveDraft('run-a', 'ask', { mode: 'reject', note });
  assert.deepEqual(readDraft('run-a', 'ask'), { mode: 'reject', note }, 'exact text, whitespace included');
  assert.deepEqual(readDraft('run-b', 'ask'), { mode: null, note: '' }, 'another run with the same approval id');
  assert.deepEqual(readDraft('run-a', 'other'), { mode: null, note: '' }, 'another approval in the same run');
  saveDraft('run-a\u0000x', 'y', { mode: 'edit', note: 'z' });
  assert.deepEqual(readDraft('run-a', 'x\u0000y'), { mode: null, note: '' }, 'keys cannot collide through separators');
  saveDraft('run-a', 'ask', { mode: null, note: '' });
  assert.deepEqual(readDraft('run-a', 'ask'), { mode: null, note: '' });
  saveDraft('run-a', 'ask', { mode: 'edit', note: 'x' });
  clearDraft('run-a', 'ask');
  assert.deepEqual(readDraft('run-a', 'ask'), { mode: null, note: '' });
});

test('a runtime approval keeps the proposal it cites through replay', () => {
  const history = new ThreadHistory();
  history.append([{ seq: 1, type: 'rolecrew.approval.requested', at: '2026-11-27T10:00:00Z', actor: { kind: 'agent', id: 'lead' },
    payload: { approvalId: 'w', turnId: 't1', proposalId: 't1/p1', kind: 'write', detail: 'Write', files: ['a.cs'], rule: 'r' } }]);
  assert.equal(history.visible('Needs you')[0].request.proposalId, 't1/p1');
});
