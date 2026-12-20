import React, { useMemo, useRef, useState } from 'react';
import { useVirtualizer } from '@tanstack/react-virtual';
import { Icon } from '../design/Icon.js';
import { AgentOutputPanel } from './AgentOutput.jsx';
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

// The run checks with their status words: the Trace tab's Checks view and the inspector's footer.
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

// The run's Checks, Events and Output (RD-05: once the bottom panel, now beside Spans in the Trace tab), read from the
// open run's one recorded history.
export function RunPanelView({ panel, run, client, history, revision, error, retry, openSpan, connected }) {
  const caughtUp = history.lastSeq > 0 || run.lastSeq === 0;
  let content;
  if (panel === 'Output') content = <AgentOutputPanel output={history.output} />;
  else if (error) content = <div role="alert" className="panel-state">
    <p>Couldn’t read this run’s events. {reasonText(error)}</p><button onClick={retry}>Retry</button></div>;
  else if (!caughtUp) content = <p className="panel-state muted" role="status">Loading {panel === 'Checks' ? 'run checks' : 'events'}…</p>;
  else if (panel === 'Checks') content = <ChecksList checks={runChecks({ run, history, connected })} />;
  else content = <EventsPanel history={history} revision={revision} />;
  return content;
}
