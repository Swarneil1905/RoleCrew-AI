import React, { useContext, useEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { useVirtualizer } from '@tanstack/react-virtual';
import { Icon } from '../design/Icon.js';
import { AgentOutputPanel, OutputHost } from './AgentOutput.jsx';
import { spanTiming, traceRange, traceRefresh } from './inspector-model.mjs';
import { runChecks } from './run-checks.mjs';
import './run-panel.css';

export const spanKinds = { invoke_agent: 'agent', chat: 'chat', execute_tool: 'tool', handoff: 'handoff', approval: 'approval' };
export const checkIcons = { pass: 'done', warn: 'waiting', fail: 'failed', notyet: 'idle' };
const checkWords = { pass: 'pass', warn: 'warn', fail: 'fail', notyet: 'not yet' };
const clock = new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit', second: '2-digit' });
const number = new Intl.NumberFormat();
// Electron prefixes errors from the main process; show only the core's own message.
const reasonText = message => String(message || '').replace(/^Error invoking remote method '[^']*': (Error: )?/, '');
const attributes = span => Object.fromEntries((span.attributes || []).map(({ key, value }) => [key, value]));
export function durationText(ms) {
  if (ms == null) return 'Open';
  if (ms < 1000) return ms + ' ms';
  if (ms < 59950) return number.format(Math.round(ms / 100) / 10) + ' s';
  const seconds = Math.round(ms / 1000); // Round once, so 119.6 s reads 2m 0s, never 1m 60s.
  return Math.floor(seconds / 60) + 'm ' + (seconds % 60) + 's';
}
export function spanSummary(span) {
  const attrs = attributes(span);
  const tokens = ['gen_ai.usage.input_tokens', 'gen_ai.usage.output_tokens'].reduce((sum, key) => sum + (Number(attrs[key]) || 0), 0);
  return { attrs, kind: spanKinds[span.name] || span.name, agent: attrs['gen_ai.agent.name'] || attrs['gen_ai.agent.id'] || '',
    label: attrs['gen_ai.tool.name'] || attrs['gen_ai.request.model'] || attrs['gen_ai.agent.name'] || attrs['gen_ai.agent.id'] || span.name,
    tokens: tokens || null, cost: attrs['rolecrew.cost.usd'] ?? null };
}

// The latest ten spans, newest first. Opening one selects that exact span in the Inspector tab.
function TracePanel({ run, client, openSpan }) {
  const [spans, setSpans] = useState(null);
  const [error, setError] = useState('');
  const refresh = useRef(null);
  useEffect(() => {
    const subscription = traceRefresh(client, run.runId, data => { setSpans(data); setError(''); }, reason => setError(reason.message));
    refresh.current = subscription;
    return () => subscription.stop();
  }, [client, run.runId]);
  useEffect(() => { refresh.current.request(); }, [client, run.runId, run.lastSeq]);
  const latest = useMemo(() => [...(spans || [])].sort((a, b) => Date.parse(b.startedAt) - Date.parse(a.startedAt)).slice(0, 10), [spans]);
  const range = useMemo(() => traceRange(spans || []), [spans]);
  if (error) return <div role="alert" className="panel-state"><p>Couldn’t load the trace. {reasonText(error)}</p>
    <button onClick={() => refresh.current.request()}>Retry</button></div>;
  if (spans === null) return <p className="panel-state muted" role="status">Loading spans…</p>;
  if (!latest.length) return <p className="panel-state muted">No spans recorded yet. Spans appear when an agent starts a turn.</p>;
  return <table className="panel-trace" aria-label="Latest spans"><thead><tr><th scope="col">Span</th><th scope="col">Agent</th>
    <th scope="col">Time</th><th scope="col">Tokens</th><th scope="col">Cost</th><th scope="col"><span className="sr-only">Open</span></th></tr></thead>
    <tbody>{latest.map(span => {
      const summary = spanSummary(span);
      return <tr key={span.spanId} data-span-id={span.spanId}>
        <th scope="row"><span className="span-kind">{summary.kind}</span> {summary.label}</th><td>{summary.agent || '·'}</td>
        <td>{durationText(spanTiming(span, ...range).duration)}</td><td>{summary.tokens == null ? '·' : number.format(summary.tokens)}</td>
        <td>{summary.cost == null ? '·' : '$' + summary.cost}</td>
        <td><button className="row-link" onClick={() => openSpan(span.spanId)}
          aria-label={'Open ' + summary.kind + ' ' + summary.label + ' in Inspector'}>Open in Inspector</button></td></tr>;
    })}</tbody></table>;
}

export function ChecksList({ checks }) {
  return <ul className="run-checks" aria-label="Run checks">{checks.map(check => <li key={check.id} className={'check-' + check.status}>
    <span className={'check-status state-' + checkIcons[check.status]}><Icon name={checkIcons[check.status]} />{checkWords[check.status]}</span>
    <strong>{check.title}</strong> <span className="muted">{check.detail}</span>{check.fix && <small>{check.fix}</small>}</li>)}</ul>;
}

// Every recorded event of the run, virtualized so 10,000 rows stay a few dozen DOM nodes, with a type filter.
function EventsPanel({ history, revision }) {
  const [type, setType] = useState('');
  const viewport = useRef(null);
  const types = useMemo(() => [...new Set(history.events.map(event => event.type))].sort(), [history, revision]);
  const rows = useMemo(() => type ? history.events.filter(event => event.type === type) : history.events, [history, revision, type]);
  const virtual = useVirtualizer({ count: rows.length, getScrollElement: () => viewport.current, estimateSize: () => 22, overscan: 12 });
  return <div className="panel-events">
    <label>Type <select aria-label="Filter events by type" value={type} onChange={event => setType(event.target.value)}>
      <option value="">All types ({history.events.length})</option>{types.map(item => <option key={item}>{item}</option>)}</select></label>
    {!rows.length ? <p className="panel-state muted">{type ? 'No events of this type.' : 'No events recorded.'}</p>
      : <div className="panel-events-viewport" ref={viewport} tabIndex={0} role="table" aria-label="Run events" aria-rowcount={rows.length}>
        <div style={{ height: virtual.getTotalSize(), position: 'relative' }}>{virtual.getVirtualItems().map(item => {
          const event = rows[item.index];
          return <div key={event.seq} role="row" aria-rowindex={item.index + 1} className="panel-event" style={{ transform: `translateY(${item.start}px)` }}>
            <span role="cell" className="mono">#{event.seq}</span><span role="cell"><time dateTime={event.at}>{clock.format(Date.parse(event.at))}</time></span>
            <span role="cell" className="mono">{event.type}</span><span role="cell">{event.actor}</span></div>;
        })}</div></div>}
  </div>;
}

// The bottom panel's run tabs, rendered by the open run so they share its one recorded history.
export function RunPanel({ run, client, history, revision, error, retry, openSpan }) {
  const { host, panel, connected } = useContext(OutputHost) || {};
  if (!host) return null;
  const caughtUp = history.lastSeq > 0 || run.lastSeq === 0;
  let content;
  if (panel === 'Output') content = <AgentOutputPanel output={history.output} />;
  else if (panel === 'Trace') content = <TracePanel run={run} client={client} openSpan={openSpan} />;
  else if (error) content = <div role="alert" className="panel-state">
    <p>Couldn’t read this run’s events. {reasonText(error)}</p><button onClick={retry}>Retry</button></div>;
  else if (!caughtUp) content = <p className="panel-state muted" role="status">Loading {panel === 'Checks' ? 'run checks' : 'events'}…</p>;
  else if (panel === 'Checks') content = <ChecksList checks={runChecks({ run, history, connected })} />;
  else content = <EventsPanel history={history} revision={revision} />;
  return createPortal(content, host);
}
