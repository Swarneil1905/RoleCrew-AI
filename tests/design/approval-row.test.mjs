import test from 'node:test';
import assert from 'node:assert/strict';
import { ThreadHistory } from '../../src/app/renderer/thread-model.mjs';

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

