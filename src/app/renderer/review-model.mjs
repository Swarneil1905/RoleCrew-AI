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
    request: item, preview, pending: true, state: 'Needs you',
    rule: item.rule, requestSeq: item.seq ?? undefined, at: item.requestedAt };
}
