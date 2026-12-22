import React, { useEffect, useState } from 'react';
import { SummaryRequest } from './SummaryRequest.jsx';
import { Icon } from '../../design/Icon.js';
import { approveParams, canApprove, inboxRow } from '../review-model.mjs';
import { barMessage, messageFor } from './native-model.mjs';

// The bar above the run detail: the open approval with its two quick actions, then a confirmation to dismiss, or the reason a run stopped.
// The caller keys it by run, so a confirmation never follows you to another run.
export function RunMessage({ run, client, refresh, navigate, summary }) {
  const [item, setItem] = useState(null);
  const [preview, setPreview] = useState(null);
  const [state, setState] = useState({ busy: false, error: '' });
  const [allowed, setAllowed] = useState(null);
  const waiting = run.pendingApprovals > 0 || run.state === 'awaiting_approval';
  useEffect(() => {
    let live = true;
    setItem(null); setPreview(null);
    if (!waiting) return undefined;
    client.request('approvals.list', { runId: run.runId }).then(async ({ approvals }) => {
      const first = approvals[0] || null;
      const loaded = first?.previewId ? await client.request('preview.get', { previewId: first.previewId }).catch(() => null) : null;
      if (live) { setItem(first); setPreview(loaded?.previewId === first?.previewId ? loaded : null); }
    }).catch(() => {});
    return () => { live = false; };
  }, [client, run.runId, run.lastSeq, run.pendingApprovals, waiting]);
  const open = messageFor(run, item);
  const message = barMessage(open, item, allowed);
  if (run.replyIssue && !summary) return null;
  if (!message) return null;
  const row = item && inboxRow(item, preview);
  const answerable = item && item.kind !== 'ask_human';
  const go = tab => navigate?.({ type: 'selectTab', tab });
  async function allow() {
    setState({ busy: true, error: '' });
    try { await client.request('approvals.decide', approveParams(row)); }
    catch (reason) { setState({ busy: false, error: reason?.message || 'Could not send the decision.' }); return; }
    setAllowed({ approvalId: row.approvalId, who: open.who }); setState({ busy: false, error: '' });
    await Promise.resolve(refresh?.()).catch(() => {}); // The decision is recorded; the run list reports its own refresh errors.
  }
  if (summary && message.kind === 'approval') {
    return <SummaryRequest {...summary} item={item} approve={row && canApprove(row) ? allow : null} busy={state.busy} error={state.error} />;
  }
  return <div className="analyst-message" data-kind={message.kind} role={message.kind === 'error' ? 'alert' : 'status'}>
    <Icon name={message.kind === 'error' ? 'failed' : message.kind === 'done' ? 'done' : 'waiting'} />
    <span className="analyst-message-text"><strong>{message.title}</strong><span>{state.error || message.detail}</span></span>
    {message.kind === 'error' && <button onClick={() => go('inspector')}>Open Trace</button>}
    {message.kind === 'done' && <button autoFocus onClick={() => setAllowed(null)}>Dismiss</button>}
    {message.kind === 'approval' && <>
      <button onClick={() => go(answerable ? 'diff' : 'thread')}>{answerable ? 'Review changes' : 'Open conversation'}</button>
      {answerable && <button className="primary" disabled={state.busy || !canApprove(row)} onClick={allow}>Allow</button>}</>}
  </div>;
}
