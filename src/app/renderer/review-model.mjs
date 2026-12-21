import { ageSince } from './sidebar-model.mjs';

const kinds = { write: 'File edit', command: 'Command', ask_human: 'Question', every_step: 'Model request', budget: 'Budget', spawn: 'Agent' };
export function reviewLabel(item) {
  const kind = kinds[item.kind] || 'Request';
  const files = item.files || [];
  const edit = item.kind === 'write' && files.length;
  const file = edit && (files.length === 1 ? files[0].split(/[\\/]/).at(-1) : files.length + ' files');
  const title = edit ? 'Edit ' + file : item.detail || kind;
  const actor = item.agentId || 'Agent';
  const heading = edit ? actor + ' wants to edit ' + file : actor + ' · ' + kind;
  return { title, kind, heading: item.decision ? actor + ' · ' + title : heading };
}

export function reviewAge(item, now) {
  const age = ageSince(item.decidedAt || item.requestedAt, now);
  if (!age || age === 'now') return [age, age];
  const count = age.slice(0, -1);
  const unit = { m: 'minute', h: 'hour', d: 'day' }[age.at(-1)];
  return [age, count + ' ' + unit + (count === '1' ? '' : 's') + ' ago'];
}

export const reusable = row => !!(row.pending && row.request?.kind === 'every_step' && row.request.savableRuleId
  && row.preview?.previewId === row.approvalId && canApprove(row));
export const ruleScope = 'Allow this agent to repeat the same instruction for this crew in this workspace. '
  + 'The model, destination, prices and limits must match.';

// Approve is allowed only once the packet is loaded, and a dispatch needs its consent scope.
// The inbox, thread and run message bar share this.
export const canApprove = row => typeof row.preview?.packet === 'string'
  && (row.approvalId !== row.preview?.previewId || !!row.preview?.consentScope);
export function approveParams(row) {
  const params = { approvalId: row.approvalId, decision: 'approve' };
  if (row.approvalId === row.preview?.previewId) {
    // Earlier hosts bind dispatch consent through note.
    params[row.request ? 'consentScope' : 'note'] = row.preview.consentScope;
  }
  return params;
}

// The thread's approval row from a cross-run inbox entry, so both places show the same copy and send the same decision.
export function inboxRow(item, preview) {
  return { key: item.runId + ':' + item.approvalId, approvalId: item.approvalId, actor: item.agentId || 'Agent', text: item.detail,
    request: item, preview, pending: !item.decision, state: 'Needs you',
    rule: item.rule, requestSeq: item.seq ?? undefined, at: item.requestedAt };
}
