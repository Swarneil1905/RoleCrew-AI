import React, { useEffect, useState } from 'react';
import { Icon } from '../../design/Icon.js';
import { approveParams, canApprove, inboxRow } from '../review-model.mjs';
import { messageFor } from './native-model.mjs';

// The bar above the run detail: the open approval with its two quick actions, or the reason a run stopped.
export function RunMessage({ run, client, refresh, navigate }) {
  const [item, setItem] = useState(null);
  const [preview, setPreview] = useState(null);
  const [state, setState] = useState({ busy: false, error: '' });
  const waiting = run.pendingApprovals > 0 || run.state === 'awaiting_approval';
  useEffect(() => {
    let live = true;
    setItem(null); setPreview(null);
    if (!waiting) return undefined;
    client.request('approvals.list', { runId: run.runId }).then(async ({ approvals }) => {
      const first = approvals[0] || null;
      const loaded = first?.previewId ? await client.request('preview.get', { previewId: first.previewId }).catch(() => null) : null;
      if (live) { setItem(first); setPreview(loaded); }
    }).catch(() => {});
    return () => { live = false; };
  }, [client, run.runId, run.lastSeq, run.pendingApprovals, waiting]);
  const message = messageFor(run, item);
  if (!message) return null;
  const row = item && inboxRow(item, preview);
  const answerable = item && item.kind !== 'ask_human';
  const go = tab => navigate?.({ type: 'selectTab', tab });
  async function allow() {
    setState({ busy: true, error: '' });
    try { await client.request('approvals.decide', approveParams(row)); await refresh?.(); setState({ busy: false, error: '' }); }
    catch (reason) { setState({ busy: false, error: reason?.message || 'Could not send the decision.' }); }
  }
  return <div className="analyst-message" role={message.kind === 'error' ? 'alert' : 'status'}>
    <Icon name={message.kind === 'error' ? 'failed' : 'waiting'} />
    <span className="analyst-message-text"><strong>{message.title}</strong><span>{state.error || message.detail}</span></span>
    {message.kind === 'error' && <button onClick={() => go('inspector')}>Open Trace</button>}
    {message.kind === 'approval' && <>
      <button onClick={() => go(answerable ? 'diff' : 'thread')}>{answerable ? 'Review changes' : 'Open conversation'}</button>
      {answerable && <button className="primary" disabled={state.busy || !canApprove(row)} onClick={allow}>Allow</button>}</>}
  </div>;
}
