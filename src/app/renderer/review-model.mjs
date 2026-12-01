// The thread's approval row from a cross-run inbox entry, so both places show the same copy and send the same decision.
export function inboxRow(item, preview) {
  return { key: item.runId + ':' + item.approvalId, approvalId: item.approvalId, actor: item.agentId || 'Agent', text: item.detail,
    request: item, preview, pending: true, state: 'Needs you',
    rule: item.rule, requestSeq: item.seq ?? undefined, at: item.requestedAt };
}
