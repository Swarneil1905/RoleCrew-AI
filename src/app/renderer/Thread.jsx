import React, { useCallback, useEffect, useLayoutEffect, useMemo, useReducer, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { Briefing } from './Briefing.jsx';
import { LedgerPanel } from './LedgerPanel.jsx';
import { OutputPortal } from './AgentOutput.jsx';
import { useVirtualizer } from '@tanstack/react-virtual';
import { filters, ThreadHistory, handoffTraceEvents } from './thread-model.mjs';
import { ApprovalRow, PacketSheet } from './ApprovalRow.jsx';
import './thread.css';
import { DiffReview } from './DiffReview.jsx';

// The desktop owns one subscription per run. Serialize registration and release
// for that run when a tab closes and reopens during an outstanding IPC request.
const subscriptions = new Map();
function enqueue(runId, action) {
  const next = (subscriptions.get(runId) || Promise.resolve()).catch(() => {}).then(action);
  subscriptions.set(runId, next);
  next.finally(() => { if (subscriptions.get(runId) === next) subscriptions.delete(runId); }).catch(() => {});
  return next;
}

export function Thread({ run, client, refresh }) {
  return run ? <RunThread key={run.runId} run={run} client={client} refresh={refresh} /> : <p>Select a run to read its thread.</p>;
}

function RunThread({ run, client, refresh }) {
  const runId = run.runId;
  const [briefing,setBriefing] = useState(null);
  const [history] = useState(() => new ThreadHistory());
  const [revision, redraw] = useReducer(value => value + 1, 0);
  const [error, setError] = useState('');
  const [attempt, retry] = useReducer(value => value + 1, 0);
  const readArtifact = useCallback(hash => client.request('inspector.blob', { hash }), [client]);
  useEffect(() => {
    let active = true, frame = 0, subscription;
    setError('');
    const detach = window.rolecrew.subscribe(batch => {
      if (!active || batch.params.runId !== runId) return;
      history.append(batch.params.events);
      if (!frame) frame = requestAnimationFrame(() => { frame = 0; redraw(); });
    });
    enqueue(runId, async () => {
      if (active) subscription = await client.request('events.subscribe', { runId, afterSeq: history.lastSeq });
    }).catch(reason => { if (active) setError(reason.message || 'Could not open the thread.'); });
    return () => {
      active = false;
      detach();
      cancelAnimationFrame(frame);
      enqueue(runId, async () => { if (subscription) await client.request('events.unsubscribe', subscription); }).catch(() => {});
    };
  }, [runId, client, history, attempt]);
  if (briefing ?? (run.state === 'completed' && run.crewId === 'crew:analyst-debate')) return <Briefing history={history} revision={revision} runId={runId}
    ready={!error && run.state === 'completed' && history.lastSeq >= run.lastSeq} close={()=>setBriefing(false)} />;
  return <div className="thread-with-ledger"><ThreadLog openBriefing={()=>setBriefing(true)} history={history} revision={revision} error={error} retry={retry} readArtifact={readArtifact} onDecision={async params => {
    await client.request('approvals.decide', params);
    await refresh?.();
  }} /><LedgerPanel model={history.ledger} revision={history.ledger.revision} /></div>;
}

const clock = new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit' });
function ArtifactDetails({ record, readArtifact, openTrace }) {
  const [result, setResult] = useState(null);
  useEffect(() => {
    let active = true;
    readArtifact(record.blobHash).then(blob => {
      if (active) setResult({ value: JSON.parse(blob.content) });
    }).catch(error => { if (active) setResult({ error: error?.message || 'Couldn’t open this artifact.' }); });
    return () => { active = false; };
  }, [record.blobHash, readArtifact]);
  if (!result) return <p role="status">Loading {record.kind}…</p>;
  if (result.error) return <p role="alert">{result.error}</p>;
  const { kind, trace, ...body } = result.value;
  return <section aria-label="Handoff artifact"><strong>{kind}</strong>
    <pre style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{kind === 'report' ? [body.summary, ...body.findings].join('\n') : JSON.stringify(body, null, 2)}</pre>
    <button className="handoff-trace-link" type="button" aria-haspopup="dialog"
      onClick={event => openTrace(trace, event.currentTarget)}>View trace · events {trace.fromSeq}–{trace.toSeq}</button></section>;
}
function TraceDialog({ trace, events, close }) {
  const dialog = useRef(null);
  const [page, setPage] = useState(0);
  const pageSize = 20;
  const offset = page * pageSize;
  useEffect(() => {
    const node = dialog.current;
    node.showModal();
    return () => node.close();
  }, []);
  return createPortal(<dialog className="packet-sheet handoff-trace" ref={dialog} aria-labelledby="handoff-trace-title"
    onCancel={event => { event.preventDefault(); close(); }}>
    <header><h2 id="handoff-trace-title">Handoff trace</h2><button type="button" autoFocus onClick={close}>Close</button></header>
    <p>{trace.fromAgent} → {trace.toAgent} · Events {trace.fromSeq}–{trace.toSeq}</p>
    {events.length !== trace.toSeq - trace.fromSeq + 1 && <p role="status">Some events in this range are unavailable.</p>}
    <ol aria-label="Recorded events">{events.slice(offset, offset + pageSize).map(event =>
      <li key={event.seq}><details><summary><code>#{event.seq}</code> <strong>{event.type}</strong> <span>{event.actor.id || event.actor.kind}</span></summary>
        <pre aria-label={'Recorded payload for event ' + event.seq}>{JSON.stringify(event.payload, null, 2)}</pre></details></li>
    )}</ol>
    {events.length > pageSize && <nav aria-label="Trace pages">
      <button type="button" disabled={!page} onClick={() => setPage(page - 1)}>Previous</button>
      <span aria-live="polite">Page {page + 1} of {Math.ceil(events.length / pageSize)}</span>
      <button type="button" disabled={offset + pageSize >= events.length} onClick={() => setPage(page + 1)}>Next</button>
    </nav>}
  </dialog>, document.body);
}
function Row({ row, expanded, toggle, approval, artifact, readArtifact, openTrace }) {
  let content = row.text;
  if (row.approvalId) content = <ApprovalRow row={row} {...approval} />;
  else if (row.kind === 'tools') {
    const calls = [...row.calls.values()];
    const label = calls.length + (calls.length === 1 ? ' tool call' : ' tool calls');
    content = <><button type="button" aria-expanded={expanded} onClick={toggle}>{expanded ? '▾' : '▸'} {label} · {calls[0].name}</button>
      {expanded && <ul>{calls.map(call => <li key={call.toolCallId}><strong>{call.name}</strong> · {call.ok == null ? 'Running' : call.ok ? 'Completed' : 'Failed'}
        {call.argsDigest && <div>Input <code>{call.argsDigest}</code></div>}{call.resultDigest && <div>Result <code>{call.resultDigest}</code></div>}</li>)}</ul>}</>;
  } else if (row.kind === 'handoff') {
    content = <><button type="button" aria-expanded={expanded} onClick={toggle}>{expanded ? '▾' : '▸'} Handoff</button> {row.text}
      {expanded && <div>{row.inputs?.length ? 'Inputs · ' + row.inputs.join(', ') : 'No inputs recorded'}
        {artifact && readArtifact ? <ArtifactDetails record={artifact} readArtifact={readArtifact} openTrace={openTrace} /> : row.artifact && <div>Artifact · {row.artifact}</div>}</div>}</>;
  }
  return <><time dateTime={row.at} title={row.at}>{clock.format(new Date(row.at))}</time>
    <strong className="thread-actor">{row.actor}</strong><div className="thread-content">{content}
      {!row.approvalId && <>{row.note && <div>{row.note}</div>}{row.rule && <div>Rule · {row.rule}</div>}
      {row.state && <span className={'thread-state' + (row.pending ? ' pending' : '')}>{row.state}</span>}</>}</div></>;
}

export function ThreadLog({ history, revision, error, retry, onDecision, readArtifact, openBriefing }) {
  const [filter, setFilter] = useState('All');
  const [reviewOpen, setReviewOpen] = useState(false);
  const reviewButton = useRef(null);
  const [expanded, setExpanded] = useState(new Set());
  const [newActivity, setNewActivity] = useState(false);
  const [announcement, setAnnouncement] = useState('');
  const [sheet, setSheet] = useState(null);
  const [traceView, setTraceView] = useState(null);
  const [approvalNotice, setApprovalNotice] = useState('');
  const announced = useRef(new Set());
  const submissions = useRef(new Map());
  const [, updateApproval] = useReducer(value => value + 1, 0);
  const summary = useRef(''), announceTimer = useRef(0);
  const viewport = useRef(null), following = useRef(true), pendingFocus = useRef(null);
  const rows = useMemo(() => history.visible(filter), [history, filter, revision]);
  useEffect(() => {
    const titles = [];
    for (const row of history.visible('Needs you')) {
      if (row.approvalId && !announced.current.has(row.approvalId)) {
        announced.current.add(row.approvalId);
        titles.push(row.text);
      }
    }
    if (titles.length) setApprovalNotice('Approval needed. ' + titles.join('. '));
  }, [history, history.lastApprovalSeq]);
  async function decide(row, params) {
    if (!onDecision || !row.pending || submissions.current.get(row.key)?.busy) return;
    submissions.current.set(row.key, { busy: true });
    updateApproval();
    try { await onDecision(params); }
    catch (error) {
      submissions.current.set(row.key, { error: error?.message || 'Decision could not be submitted.' });
      updateApproval();
    }
  }
  function closeSheet() {
    setSheet(null);
    requestAnimationFrame(() => {
      if (document.activeElement === document.body) (sheet.trigger.isConnected ? sheet.trigger : viewport.current)?.focus();
    });
  }
  const keyFor = useCallback(index => rows[index].key, [rows]);
  const virtual = useVirtualizer({ count: rows.length, getScrollElement: () => viewport.current,
    estimateSize: () => 52, getItemKey: keyFor, overscan: 6 });
  const items = virtual.getVirtualItems();
  const height = virtual.getTotalSize();

  useLayoutEffect(() => {
    if (following.current && viewport.current) viewport.current.scrollTop = viewport.current.scrollHeight;
  }, [height, revision, filter]);
  useEffect(() => { if (!following.current) setNewActivity(true); }, [revision]);
  useEffect(() => {
    if (!rows.length) return;
    const latest = rows[rows.length - 1];
    summary.current = [latest.actor, latest.state || latest.kind, rows.length + ' entries'].join(' · ');
    if (!announceTimer.current) announceTimer.current = setTimeout(() => {
      announceTimer.current = 0;
      setAnnouncement(summary.current);
    }, 2000);
  }, [rows, revision]);
  useEffect(() => () => clearTimeout(announceTimer.current), []);
  useLayoutEffect(() => {
    if (pendingFocus.current == null) return;
    const target = viewport.current?.querySelector('[data-index="' + pendingFocus.current + '"]');
    if (target) { target.focus({ preventScroll: true }); pendingFocus.current = null; }
  });
  const toggle = key => setExpanded(previous => {
    const next = new Set(previous);
    if (next.has(key)) next.delete(key); else next.add(key);
    return next;
  });
  function navigate(e) {
    if (e.defaultPrevented || e.isComposing || !rows.length || e.target.closest('textarea,input,select,[contenteditable=true]')) return;
    const current = e.target.closest('[data-index]');
    if (current && !e.repeat && !e.metaKey && !e.altKey && e.ctrlKey) {
      const selector = e.key === 'Enter' && !e.shiftKey ? '[data-approve]' :
        e.key === 'Backspace' && e.shiftKey ? '[data-reject]' : null;
      const action = selector && current.querySelector(selector);
      if (action && !action.disabled) { e.preventDefault(); action.click(); }
    }
    if (e.altKey || e.ctrlKey || e.metaKey) return;
    const index = current ? Number(current.dataset.index) : (virtual.range?.startIndex ?? 0);
    if (e.key === 'Enter' && current === e.target && rows[index].approvalId) {
      e.preventDefault(); current.querySelector('[data-packet]')?.click(); return;
    }
    if (e.key === 'Enter' && current === e.target && ['tools','handoff'].includes(rows[index].kind)) {
      e.preventDefault(); toggle(rows[index].key); return;
    }
    const next = ({ j:index+1, k:index-1, ArrowDown:index+1, ArrowUp:index-1, Home:0, End:rows.length-1 })[e.key];
    if (next == null) return;
    e.preventDefault();
    const target = Math.max(0, Math.min(rows.length - 1, next));
    pendingFocus.current = target;
    virtual.scrollToIndex(target, { align: 'auto' });
    const node = viewport.current.querySelector('[data-index="' + target + '"]');
    if (node) { node.focus({ preventScroll:true }); pendingFocus.current = null; }
  }
  return <section className={'run-thread' + (reviewOpen ? ' reviewing-diff' : '')} aria-label="Conversation thread">
    <span className="thread-announcement" role="status">{announcement}</span>
    <div className="thread-filters" role="group" aria-label="Filter thread">{filters.map(label =>
      <button key={label} type="button" aria-pressed={filter === label} onClick={() => {
        following.current = true; setNewActivity(false); setFilter(label);
      }}>{label}</button>)}
      {openBriefing && <button onClick={openBriefing}>Briefing</button>}
      <button className="diff-trigger" ref={reviewButton} aria-pressed={reviewOpen}
        onClick={() => setReviewOpen(previous => !previous)}>Changes{history.diffs.size > 0 && ' · ' + history.diffs.size}</button></div>
    {error && <p role="alert">{error} <button onClick={retry}>Retry</button></p>}
    <span className="thread-announcement" role="alert">{approvalNotice}</span>
    <div className="thread-viewport" role="log" aria-label="Run events" aria-live="off" tabIndex={0} ref={viewport}
      onKeyDown={e => { if (e.currentTarget.contains(e.target)) navigate(e); }} onScroll={e => {
        const el = e.currentTarget;
        following.current = el.scrollHeight - el.scrollTop - el.clientHeight < 8;
        if (following.current) setNewActivity(false);
      }}>
      {!rows.length && <p className="thread-empty">{filter === 'All' ? 'No conversation yet.' : 'No matching activity.'}</p>}
      <OutputPortal output={history.output} />
      <div className="thread-spacer" style={{ height }}>{items.map(item => {
        const row = rows[item.index];
        return <article className="thread-row" key={item.key} data-index={item.index} ref={virtual.measureElement} tabIndex={-1}
          style={{ transform: 'translateY(' + item.start + 'px)' }}>
          <Row row={row} expanded={expanded.has(row.key)} toggle={() => toggle(row.key)} artifact={history.artifacts.get(row.artifact)} readArtifact={readArtifact}
            openTrace={(trace, trigger) => setTraceView({ trace, trigger, events: handoffTraceEvents(row.trace, trace) })}
            approval={{ decide, submission: submissions.current.get(row.key), showPacket: (row, trigger) => setSheet({ row, trigger }) }} />
        </article>;
      })}</div>
    </div>
    {sheet && <PacketSheet row={sheet.row} onClose={closeSheet} />}
    {traceView && <TraceDialog {...traceView} close={() => {
      setTraceView(null);
      requestAnimationFrame(() => (traceView.trigger.isConnected ? traceView.trigger : viewport.current)?.focus({ preventScroll: true }));
    }} />}
    {newActivity && <button className="thread-follow" onClick={() => { following.current = true; viewport.current.scrollTop = viewport.current.scrollHeight; setNewActivity(false); }}>New activity ↓</button>}
    {reviewOpen && <DiffReview proposals={history.diffs} close={() => { setReviewOpen(false); reviewButton.current?.focus(); }} />}
  </section>;
}
