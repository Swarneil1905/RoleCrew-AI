import React, { useCallback, useEffect, useLayoutEffect, useMemo, useReducer, useRef, useState } from 'react';
import { ArtifactDetails, TraceDialog } from './HandoffTrace.jsx';
import { useVirtualizer } from '@tanstack/react-virtual';
import { filters, handoffTraceEvents } from './thread-model.mjs';
import { conversationFilters, conversationItems, memberRole, toolSummary } from './conversation-model.mjs';
import { clockTime } from './run-header-model.mjs';
import { ApprovalRow, PacketSheet } from './ApprovalRow.jsx';
import { WorkingLine } from './WorkingLine.jsx';
import { AgentMessage, Button, ExpandChip, OwnerMessage, Segmented } from '../design/components.jsx';
import './thread.css';

const toolLabel = call => call.summary ? call.name + ' · ' + call.summary : call.name;
const clock = new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit' });
function Row({ row, expanded, toggle, approval, names, ...handoff }) {
  let content = row.text;
  if (row.approvalId) content = <ApprovalRow row={row} {...approval} />;
  else if (row.kind === 'tools') {
    const calls = [...row.calls.values()];
    const label = calls.length + (calls.length === 1 ? ' tool call' : ' tool calls');
    // QA-06: where the tool looked, and why it failed; digests stay in the Inspector.
    content = <><button type="button" aria-expanded={expanded} onClick={toggle}>{expanded ? '▾' : '▸'} {label} · {toolLabel(calls[0])}</button>
      {expanded && <ul>{calls.map(call => <li key={call.toolCallId}>
        <strong>{toolLabel(call)}</strong> · {call.ok == null ? 'Running' : call.ok ? 'Completed' : 'Failed'}
        {call.failure && <div>{call.failure}</div>}</li>)}</ul>}</>;
  } else if (row.kind === 'handoff') content = <Handoff row={row} expanded={expanded} toggle={toggle} {...handoff} />;
  return <><time dateTime={row.at} title={row.at}>{clock.format(new Date(row.at))}</time>
    <strong className="thread-actor">{names?.[row.actor] || row.actor}</strong><div className="thread-content">{content}
      {!row.approvalId && <>{row.note && <div>{row.note}</div>}{row.rule && <div>Rule · {row.rule}</div>}
      {row.state && <span className={'thread-state' + (row.pending ? ' pending' : '')}>{row.state}</span>}</>}</div></>;
}

export function Handoff({ row, expanded, toggle, artifact, readArtifact, openTrace, openSpan }) {
  return <><button type="button" aria-expanded={expanded} onClick={toggle}>{expanded ? '▾' : '▸'} Handoff</button> {row.text}
      {openSpan && <button type="button" className="row-link" onClick={() => openSpan(row.seq)}>Open in Inspector</button>}
      {expanded && <div>{row.inputs?.length ? 'Inputs · ' + row.inputs.join(', ') : 'No inputs recorded'}
        {artifact && readArtifact ? <ArtifactDetails record={artifact} readArtifact={readArtifact}
          openTrace={openTrace} /> : row.artifact && <div>Artifact · {row.artifact}</div>}</div>}</>;
}

// `code` spans in agent text, as models write them. Nothing else is parsed.
const withCode = text => String(text).split(/`([^`\n]+)`/).map((part, index) => index % 2 ? <code key={index}>{part}</code> : part);

// The v0.3 Workbench conversation (RD-05 part 3): the owner on the right, each agent with its tile, model and time,
// a turn's tool calls as one line under its message, and the approvals.
function ConversationItem({ row, history, names, expanded, toggle, approval }) {
  if (row.approvalId) return <ApprovalRow row={row} {...approval} history={history} actorName={names?.[row.actor]} />;
  if (row.kind === 'user') return <OwnerMessage>{row.text}</OwnerMessage>;
  if (row.replyIssue) return <p>{row.text}</p>;
  const member = history.members.get(row.actor);
  const tools = row.kind === 'tools' ? row : row.tools;
  const calls = tools ? [...tools.calls.values()] : [];
  return <AgentMessage role={memberRole(member, row.actor)} name={names?.[row.actor] || row.actor}
    meta={[member?.model, clockTime(row.at)].filter(Boolean).join(' · ')}>
    {row.kind === 'message' && <p>{withCode(row.text)}{row.state === 'Partial' && <span className="thread-state">Partial</span>}</p>}
    {tools && <ExpandChip expanded={expanded} onClick={toggle}>{toolSummary(tools)}</ExpandChip>}
    {tools && expanded && <ul className="conversation-tools">{calls.map(call => <li key={call.toolCallId}>
      <span className="rc-mono">{toolLabel(call)}</span> · {call.ok == null ? 'Running' : call.ok ? 'Completed' : 'Failed'}
      {call.failure && <div>{call.failure}</div>}</li>)}</ul>}
  </AgentMessage>;
}
const expandable = row => ['tools', 'handoff'].includes(row?.kind) || !!row?.tools;

export function ThreadLog({ runId, names, composer, history, revision, error, retry, onDecision, readArtifact, openBriefing, showChanges, openSpan,
  variant = 'log' }) {
  const conversation = variant === 'conversation';
  const [filter, setFilter] = useState('All');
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
  const viewport = useRef(null), following = useRef(true), pendingFocus = useRef(null), latestCommand = useRef(null);
  const rows = useMemo(() => conversation ? conversationItems(history, filter) : history.visible(filter), [history, filter, revision, conversation]);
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
    if (e.key === 'Enter' && current === e.target && expandable(rows[index])) {
      e.preventDefault(); toggle(rows[index].key); return;
    }
    if (e.key === 'f') { e.preventDefault(); focusFilter(); return; }
    const next = ({ j:index+1, k:index-1, ArrowDown:index+1, ArrowUp:index-1, Home:0, End:rows.length-1 })[e.key];
    if (next == null) return;
    e.preventDefault();
    moveTo(next);
  }
  const focusFilter = () => viewport.current?.parentElement.querySelector('.thread-filters [aria-pressed=true]')?.focus();
  latestCommand.current = (id, from) => {
    if (id === 'thread.filter') return focusFilter();
    if (!rows.length) return;
    const index = Number(from?.closest?.('[data-index]')?.dataset.index ?? (virtual.range?.startIndex ?? 0) - 1);
    if (id === 'thread.expand') {
      const row = rows[index];
      if (from?.closest?.('[data-index]') && expandable(row)) { toggle(row.key); pendingFocus.current = index; }
      return;
    }
    if (id === 'thread.next' || id === 'thread.previous') return moveTo(index + (id === 'thread.next' ? 1 : -1));
    // Wrap so repeated jumps cycle through every open approval.
    const waiting = rows.findIndex((row, i) => i > index && row.pending);
    const first = waiting >= 0 ? waiting : rows.findIndex(row => row.pending);
    if (first >= 0) moveTo(first);
  };
  useEffect(() => {
    const listener = event => {
      if (event.detail.id.startsWith('thread.') && viewport.current?.isConnected) latestCommand.current(event.detail.id, event.detail.target);
    };
    window.addEventListener('rolecrew:command', listener);
    return () => window.removeEventListener('rolecrew:command', listener);
  }, []);
  function moveTo(next) {
    const target = Math.max(0, Math.min(rows.length - 1, next));
    pendingFocus.current = target;
    virtual.scrollToIndex(target, { align: 'auto' });
    const node = viewport.current.querySelector('[data-index="' + target + '"]');
    if (node) { node.focus({ preventScroll:true }); pendingFocus.current = null; }
  }
  const approvalFor = row => ({ runId, decide, submission: submissions.current.get(row.key),
    showPacket: (row, trigger, edit) => setSheet({ row, trigger, edit }),
    showChanges });
  const handoffFor = row => ({ artifact: history.artifacts.get(row.artifact), readArtifact, openSpan,
    openTrace: (trace, trigger) => setTraceView({ trace, trigger, events: handoffTraceEvents(row.trace, trace) }) });
  const choose = label => { following.current = true; setNewActivity(false); setFilter(label); };
  return <section className={'run-thread ' + (conversation ? 'run-conversation' : 'run-log')}
    aria-label={conversation ? 'Conversation' : 'Conversation thread'}>
    <span className="thread-announcement" role="status">{announcement}</span>
    {conversation ? <div className="conversation-head"><h2>Conversation</h2>
      {openBriefing && <Button variant="ghost" size={26} onClick={openBriefing}>Briefing</Button>}
      <div className="thread-filters"><Segmented label="Show" size="sm" value={filter} onChange={choose}
        options={conversationFilters.map(label => ({ value: label, label }))} /></div></div>
    : <div className="thread-filters" role="group" aria-label="Filter thread">{filters.map(label =>
      <button key={label} type="button" aria-pressed={filter === label} onClick={() => choose(label)}>{label}</button>)}
      {openBriefing && <button onClick={openBriefing}>Briefing</button>}</div>}
    {error && <p role="alert">{error} <button onClick={retry}>Retry</button></p>}
    <span className="thread-announcement" role="alert">{approvalNotice}</span>
    <div className="thread-viewport" role="log" aria-label="Run events" aria-live="off" tabIndex={0} ref={viewport}
      onKeyDown={e => { if (e.currentTarget.contains(e.target)) navigate(e); }} onScroll={e => {
        const el = e.currentTarget;
        following.current = el.scrollHeight - el.scrollTop - el.clientHeight < 8;
        if (following.current) setNewActivity(false);
      }}>
      {!rows.length && <p className="thread-empty">
        {filter === 'All' ? 'No conversation yet.' : conversation ? 'Nothing needs you.' : 'No matching activity.'}</p>}
      <div className="thread-spacer" style={{ height }}>{items.map(item => {
        const row = rows[item.index];
        return <article className="thread-row" key={item.key} data-index={item.index} ref={virtual.measureElement} tabIndex={-1}
          style={{ transform: 'translateY(' + item.start + 'px)' }}>
          {conversation ? <ConversationItem row={row} history={history} names={names} expanded={expanded.has(row.key)} toggle={() => toggle(row.key)}
            approval={approvalFor(row)} />
          : <Row row={row} names={names} expanded={expanded.has(row.key)} toggle={() => toggle(row.key)} {...handoffFor(row)} approval={approvalFor(row)} />}
        </article>;
      })}</div>
    </div>
    {history.working && <WorkingLine working={history.working} />}
    {composer}
    {sheet && <PacketSheet row={sheet.row} onClose={closeSheet} edit={sheet.edit} />}
    {traceView && <TraceDialog {...traceView} close={() => {
      setTraceView(null);
      requestAnimationFrame(() => (traceView.trigger.isConnected ? traceView.trigger : viewport.current)?.focus({ preventScroll: true }));
    }} />}
    {newActivity && <button className="thread-follow"
      onClick={() => { following.current = true; viewport.current.scrollTop = viewport.current.scrollHeight; setNewActivity(false); }}>New activity ↓</button>}
  </section>;
}
