import React, { useCallback, useEffect, useRef, useState } from 'react';
import { ApprovalRow, PacketSheet } from './ApprovalRow.jsx';
import { inboxRow } from './review-model.mjs';
import { runTitle } from './layouts/native-model.mjs';
import './review.css';

const clock = new Intl.DateTimeFormat(undefined, { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' });

// Pending approvals across every run, newest first (approvals.list without a runId).
export function ReviewInbox({ client, runs, version, openRun, refresh }) {
  const [items, setItems] = useState(null);
  const [error, setError] = useState('');
  const [previews, setPreviews] = useState(new Map());
  const [sheet, setSheet] = useState(null);
  const [submissions, setSubmissions] = useState(new Map());
  const live = useRef(true);
  const load = useCallback(async () => {
    try {
      const { approvals } = await client.request('approvals.list', {});
      const sorted = [...approvals].sort((a, b) => (Date.parse(b.requestedAt) || 0) - (Date.parse(a.requestedAt) || 0));
      const ids = [...new Set(sorted.map(item => item.previewId).filter(Boolean))];
      const loaded = await Promise.all(ids.map(previewId => client.request('preview.get', { previewId }).then(p => [previewId, p], () => null)));
      if (!live.current) return;
      setPreviews(new Map(loaded.filter(Boolean)));
      setItems(sorted); setError('');
    } catch (reason) { if (live.current) setError(reason?.message || 'The approvals could not be loaded.'); }
  }, [client]);
  useEffect(() => { live.current = true; load(); return () => { live.current = false; }; }, [load, version]);
  async function decide(row, params) {
    if (submissions.get(row.key)?.busy) return;
    setSubmissions(map => new Map(map).set(row.key, { busy: true }));
    try {
      await client.request('approvals.decide', params);
      setSubmissions(map => { const next = new Map(map); next.delete(row.key); return next; });
      await refresh?.();
      await load();
    } catch (reason) {
      setSubmissions(map => new Map(map).set(row.key, { error: reason?.message || 'Decision could not be submitted.' }));
    }
  }
  const goal = runId => runs.find(run => run.runId === runId)?.goal && runTitle(runs.find(run => run.runId === runId).goal) || runId;
  return <div className="detail-content review-inbox">
    <h1>Review</h1>
    <p className="muted">Approvals waiting for you across all runs, newest first.</p>
    {error && <div role="alert"><p>Couldn’t load approvals. {error}</p><button onClick={load}>Retry</button></div>}
    {!error && items === null && <p role="status" className="muted">Loading approvals…</p>}
    {items?.length === 0 && <p>Nothing is waiting for you. Approvals appear here when an agent asks.</p>}
    {!!items?.length && <ol className="review-list" aria-label="Approvals waiting for you">{items.map(item => {
      const row = inboxRow(item, previews.get(item.previewId));
      return <li key={row.key} data-approval-id={item.approvalId}>
        <header className="review-meta"><button className="row-link" onClick={() => openRun(item.runId, { tab: 'thread' })}>Open {goal(item.runId)}</button>
          <span>{item.agentId || 'Agent'}</span><span>{item.estUsd == null ? 'Price unknown' : '$' + item.estUsd + ' est.'}</span>
          {item.requestedAt && <time dateTime={item.requestedAt}>{clock.format(Date.parse(item.requestedAt))}</time>}</header>
        <ApprovalRow row={row} runId={item.runId} decide={decide} submission={submissions.get(row.key)}
          showPacket={(target, trigger) => setSheet({ row: target, trigger })}
          showChanges={({ path, proposalId, beforeSeq }) => openRun(item.runId,
            { tab: 'diff', diffPath: path, diffProposal: proposalId, diffSeq: beforeSeq })} />
      </li>;
    })}</ol>}
    {sheet && <PacketSheet row={sheet.row} onClose={() => { const trigger = sheet.trigger; setSheet(null); trigger?.focus(); }} />}
  </div>;
}
