import React, { useEffect, useRef, useState } from 'react';
import { AgentTile, Button, Chip, Segmented } from '../design/components.jsx';
import { clearDraft } from './approval-drafts.mjs';
import { memberRole } from './conversation-model.mjs';
import { reviewAge, reviewLabel } from './review-model.mjs';
import { runTitle } from './layouts/native-model.mjs';
import { useNow } from './use-now.js';
import { ReviewDetail } from './ReviewDetail.jsx';
import './review.css';

const views = [{ value: 'waiting', label: 'Waiting' }, { value: 'decided', label: 'Decided' }];
const key = item => JSON.stringify([item.runId, item.approvalId]);

function RequestList({ items, selected, choose, goal, now }) {
  return <ol className="review-list" aria-label="Requests">{items.map(item => {
    const { title, kind } = reviewLabel(item);
    return <li key={key(item)} data-approval-id={item.approvalId}>
      <button type="button" onClick={() => choose(key(item))} aria-pressed={item === selected}
        aria-label={[item.agentId, title, goal(item), kind, reviewAge(item, now)[1]].filter(Boolean).join(' · ')}>
        <AgentTile size={26} role={memberRole(null, item.agentId)} />
        <span className="review-title"><span>{title}</span><span>{goal(item)}</span></span>
        <span className="review-age"><time dateTime={item.decidedAt || item.requestedAt}>{reviewAge(item, now)[0]}</time><Chip>{kind}</Chip></span>
      </button>
    </li>;
  })}</ol>;
}

export function ReviewInbox({ client, runs, version, openRun, refresh }) {
  const now = useNow(60000);
  const [view, setView] = useState('waiting');
  const [pages, setPages] = useState([0]);
  const [result, setResult] = useState(null);
  const [chosen, choose] = useState(null);
  const [error, setError] = useState('');
  const [attempt, reload] = useState(0);
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState(null);
  const submitting = useRef(false);
  const waiting = view === 'waiting';
  const offset = pages.at(-1);
  const retry = () => reload(n => n + 1);
  useEffect(() => {
    let live = true;
    client.request('approvals.list', waiting ? {} : { decidedOffset: offset }).then(data => {
      if (!live) return;
      setError('');
      if (waiting) data = { ...data, approvals: [...data.approvals].sort((a, b) =>
        (Date.parse(b.requestedAt) || 0) - (Date.parse(a.requestedAt) || 0)) };
      setResult(data);
      choose(previous => data.approvals.some(item => key(item) === previous) ? previous : data.approvals.length ? key(data.approvals[0]) : null);
    }, reason => {
      if (live) { setError(reason?.message || 'Couldn’t load requests.'); setResult(null); }
    });
    return () => { live = false; };
  }, [client, version, waiting, offset, attempt]);
  const items = result?.approvals;
  const selected = items?.find(item => key(item) === chosen);
  const run = item => runs.find(entry => entry.runId === item.runId);
  const goal = item => run(item)?.goal ? runTitle(run(item).goal) : 'Run';
  const count = waiting && items ? items.length : runs.reduce((n, entry) => n + (entry.pendingApprovals || 0), 0);
  function navigate(next, stack) {
    if (next === view && stack.at(-1) === offset) return;
    setView(next); setPages(stack); setResult(null); choose(null); setError('');
  }
  async function submit(params) {
    if (submitting.current || !waiting || !selected || params.approvalId !== selected.approvalId) return;
    submitting.current = true;
    setBusy(true); setFailure(null);
    try {
      await client.request('approvals.decide', params);
      clearDraft(selected.runId, selected.approvalId);
      setResult(null);
      retry();
      await refresh?.();
    } catch (reason) {
      setFailure({ chosen, message: reason?.message || 'Couldn’t submit this decision.' });
    } finally {
      submitting.current = false;
      setBusy(false);
    }
  }
  function shortcut(event) {
    if (!event.ctrlKey || event.key !== 'Enter' || event.repeat || event.altKey || event.shiftKey || !selected) return;
    if (!event.target.closest('.review-detail, .review-list button[aria-pressed=true]')) return;
    event.preventDefault();
    event.stopPropagation();
    const form = event.target.closest('form');
    if (form) form.requestSubmit();
    else event.currentTarget.querySelector('[data-approve]:enabled')?.click();
  }
  return <div className="rc review-inbox" onKeyDown={shortcut}>
    <div className="review-sidebar">
      <div className="review-head"><h1>Review</h1><Chip tone="waiting">{count} waiting</Chip></div>
      <Segmented label="Review status" options={views} value={view} onChange={next => navigate(next, [0])} />
      {error && <div role="alert">{error} <Button onClick={retry}>Retry</Button></div>}
      {!result && !error && <p role="status">Loading requests…</p>}
      {items?.length === 0 && <p role="status">{waiting ? 'Nothing is waiting for you.' : 'No decisions on this page.'}</p>}
      {!!items?.length && <RequestList items={items} selected={selected} choose={choose} goal={goal} now={now} />}
      {!waiting && pages.length > 1 && <Button onClick={() => navigate(view, pages.slice(0, -1))}>Newer decisions</Button>}
      {!waiting && result?.nextOffset != null && <Button onClick={() => navigate(view, [...pages, result.nextOffset])}>Older decisions</Button>}
    </div>
    <div className="review-body" key={chosen}>
      {failure?.chosen === chosen && <p role="alert">{failure.message}</p>}
      {selected && <ReviewDetail item={selected} client={client} run={run(selected)} goal={goal(selected)} now={now}
        openRun={openRun} submit={submit} busy={busy} />}
    </div>
  </div>;
}
