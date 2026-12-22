import React, { useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { useVirtualizer } from '@tanstack/react-virtual';
import { parentsOf, spanTiming, traceRange, traceRefresh, traceRows, traceStats, visibleRows, rulerLabels, eventLabel } from './inspector-model.mjs';
import { useNow } from './use-now.js';
import { ChecksList, durationText, spanSummary } from './RunPanel.jsx';
import { runChecks } from './run-checks.mjs';
import { Status } from './frame/controls.jsx';
import { runTitle } from './layouts/native-model.mjs';
import './run-inspector.css';

const spanNames = { invoke_agent: 'Agent turn', chat: 'Model call', execute_tool: 'Tool call', handoff: 'Handoff', approval: 'Approval' };
const clock = new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit', second: '2-digit' });
const number = new Intl.NumberFormat();
const compact = new Intl.NumberFormat(undefined, { notation: 'compact', maximumFractionDigits: 1 });
const pageSize = 32, rowHeight = 32;

// What was sent and what came back load with the span, as the target shows them without a click.
function Payload({ client, field, id, label, empty }) {
  const [value, setValue] = useState(null);
  const [error, setError] = useState('');
  useEffect(() => {
    if (!id) return;
    let live = true;
    client.request('inspector.blob', { [field]: id }).then(data => live && setValue(data?.content ?? ''), reason => live && setError(reason.message));
    return () => { live = false; };
  }, [client, field, id]);
  return <><h4>{label}</h4>{!id ? <p className="muted">{empty}</p> : error ? <p role="alert">{error}</p>
    : value === null ? <p className="muted">Loading…</p> : <pre role="region" aria-label={label} tabIndex={0}>{value}</pre>}</>;
}

function SpanDetails({ span, client, pane }) {
  const { attrs } = spanSummary(span);
  const events = span.events || [];
  const [eventPage, setEventPage] = useState(0);
  const start = Math.min(eventPage, Math.max(0, Math.ceil(events.length / pageSize) - 1)) * pageSize;
  const began = Date.parse(span.startedAt);
  return <section className="span-details" aria-label="Span details" tabIndex={-1} ref={pane}>
    <div className="eyebrow">SELECTED SPAN</div>
    <h3>{spanNames[span.name] || span.name}{attrs['gen_ai.agent.name'] ? ' · ' + attrs['gen_ai.agent.name'] : ''}</h3>
    {attrs['rolecrew.reply_issue'] && <p>{attrs['rolecrew.reply_issue']}</p>}
    <p className="muted">{clock.format(began)}{span.endedAt ? ' → ' + clock.format(Date.parse(span.endedAt)) : ''} · {span.endedAt
      ? durationText(Date.parse(span.endedAt) - began) : 'Open'}</p>
    <h4>Attributes</h4>
    {Object.keys(attrs).length ? <dl className="span-attributes">{Object.entries(attrs).map(([key, value]) =>
      <React.Fragment key={key}><dt>{key}</dt><dd>{String(value)}</dd></React.Fragment>)}</dl> : <p className="muted">No attributes recorded.</p>}
    <Payload client={client} field="previewId" id={attrs['rolecrew.preview.id']} label="What was sent" empty="No packet was sent in this span." />
    <Payload client={client} field="hash" id={attrs['rolecrew.artifact.hash']} label="Returned" empty="Nothing came back in this span." />
    <h4>Events</h4>
    {events.length ? <ol>{events.slice(start, start + pageSize).map(event => <li key={event.seq}>
      <time dateTime={event.at}>{clock.format(Date.parse(event.at))}</time> <code>#{event.seq}</code>
      <span title={event.type}> {eventLabel(event.type)}</span></li>)}</ol>
      : <p className="muted">No events recorded.</p>}
    {events.length > pageSize && <nav aria-label="Event pages"><button disabled={!start} onClick={() => setEventPage(start / pageSize - 1)}>Previous</button>
      <span>{start + 1}–{Math.min(start + pageSize, events.length)} of {events.length}</span>
      <button disabled={start + pageSize >= events.length} onClick={() => setEventPage(start / pageSize + 1)}>Next</button></nav>}
  </section>;
}

function Stats({ stats }) {
  const items = [['Duration', stats.duration == null ? '·' : durationText(stats.duration)], ['Turns', stats.turns], ['Agents', stats.agents],
    ['Tokens', stats.tokens ? compact.format(stats.tokens) : '·'], ['Cost', stats.cost ?? 'Price unknown'], ['Open approvals', stats.approvals]];
  return <dl className="inspector-stats" aria-label="Run summary">{items.map(([label, value]) =>
    <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}</dl>;
}

// The run step by step: header stats, a virtualized span tree with a timeline, the selected span's details and the run checks.
export function RunInspector({ run, client, focusSeq, focusSpan, history, connected = true }) {
  const [spans, setSpans] = useState(null);
  const [error, setError] = useState('');
  const refresh = useRef(null);
  const [selected, setSelected] = useState(null);
  const [collapsed, setCollapsed] = useState(new Set());
  const [busy, setBusy] = useState('');
  const [result, setResult] = useState('');
  const inFlight = useRef(false), viewport = useRef(null), pane = useRef(null), pendingFocus = useRef(null), focused = useRef(null);
  useEffect(() => {
    const subscription = traceRefresh(client, run.runId, data => { setSpans(data); setError(''); }, reason => setError(reason.message));
    refresh.current = subscription;
    return () => subscription.stop();
  }, [client, run.runId]);
  useEffect(() => { refresh.current.request(); }, [client, run.runId, run.lastSeq]);
  const rows = useMemo(() => traceRows(spans || []), [spans]);
  const tree = useMemo(() => parentsOf(rows), [rows]);
  const shown = useMemo(() => visibleRows(rows, collapsed), [rows, collapsed]);
  // While any span is open the run is live: Duration and the ruler run to now and tick every second (QA-07).
  const live = (spans || []).some(span => !span.endedAt);
  const now = useNow(1000, live);
  const range = useMemo(() => traceRange(spans || [], live ? now : undefined), [spans, live, now]);
  const stats = useMemo(() => traceStats(spans || [], run, live ? now : undefined), [spans, run, live, now]);
  // The run pane is the one scroller (UI-38), so the list scrolls with it and starts this far into the pane's content.
  const [margin, setMargin] = useState(0);
  const scroller = () => viewport.current?.closest('.run-pane, .run-frame-body') || viewport.current; // the view's scrolling pane, in either layout
  const virtual = useVirtualizer({ count: shown.length, getScrollElement: scroller, estimateSize: () => rowHeight, overscan: 12, scrollMargin: margin });
  useLayoutEffect(() => {
    const list = viewport.current, box = scroller();
    if (!list || box === list) return;
    const next = Math.round(list.getBoundingClientRect().top - box.getBoundingClientRect().top + box.scrollTop);
    if (next !== margin) setMargin(next);
  });
  const selectedSpan = rows.find(row => row.span.spanId === selected)?.span || rows[0]?.span;
  function select(spanId, focus = true) {
    setSelected(spanId);
    const index = shown.findIndex(row => row.span.spanId === spanId);
    if (index >= 0) virtual.scrollToIndex(index, { align: 'auto' });
    if (focus) pendingFocus.current = spanId;
  }
  // Links name a span by id (bottom panel) or by an event in it (thread handoff). Open its ancestors, select it and focus it.
  useEffect(() => {
    const link = focusSpan ? 'span:' + focusSpan : focusSeq;
    if (!link || focused.current === link || !rows.length) return;
    const has = row => row.span.events?.some(event => event.seq === focusSeq);
    const handoff = focusSpan ? -1 : rows.findIndex(row => row.span.name === 'handoff' && has(row));
    const index = focusSpan ? rows.findIndex(row => row.span.spanId === focusSpan) : handoff >= 0 ? handoff : rows.findIndex(has);
    if (index < 0) return;
    focused.current = link;
    const target = rows[index].span.spanId;
    setCollapsed(current => {
      const next = new Set(current);
      for (let up = tree.parent.get(target); up; up = tree.parent.get(up)) next.delete(up);
      return next;
    });
    setSelected(target);
    pendingFocus.current = target;
  }, [focusSeq, focusSpan, rows, tree]);
  useEffect(() => {
    if (!pendingFocus.current) return;
    const index = shown.findIndex(row => row.span.spanId === pendingFocus.current);
    if (index < 0) return;
    const element = viewport.current?.querySelector(`[data-span-id="${CSS.escape(pendingFocus.current)}"]`);
    if (!element) { virtual.scrollToIndex(index, { align: 'auto' }); return; }
    pendingFocus.current = null;
    element.focus({ preventScroll: true });
  });
  function toggle(spanId, open) {
    setCollapsed(current => { const next = new Set(current); if (open) next.delete(spanId); else next.add(spanId); return next; });
  }
  function keyDown(event) {
    const index = shown.findIndex(row => row.span === selectedSpan);
    const id = selectedSpan?.spanId;
    const move = { ArrowDown: index + 1, ArrowUp: index - 1, Home: 0, End: shown.length - 1 }[event.key];
    if (move != null) { event.preventDefault(); const row = shown[Math.max(0, Math.min(shown.length - 1, move))]; if (row) select(row.span.spanId); return; }
    if (event.key === 'ArrowRight' && tree.children.has(id)) {
      event.preventDefault();
      if (collapsed.has(id)) toggle(id, true); else select(shown[index + 1].span.spanId);
    } else if (event.key === 'ArrowLeft') {
      event.preventDefault();
      if (tree.children.has(id) && !collapsed.has(id)) toggle(id, false);
      else if (tree.parent.get(id)) select(tree.parent.get(id));
    } else if (event.key === 'Enter') { event.preventDefault(); pane.current?.focus(); }
  }
  async function action(kind) {
    if (inFlight.current) return;
    inFlight.current = true;
    setBusy(kind); setResult('');
    try {
      if (kind === 'telemetry') setResult('Trace saved to ' + (await client.request('inspector.spans', { runId: run.runId, writeLocalFile: true })).localFile);
      else {
        const replay = kind === 'replay';
        const saved = await client.request('runs.export', replay ? { runId: run.runId, replay: true } : { runId: run.runId });
        setResult((replay ? 'Replayed ' + saved.replayedTurns + ' turns locally. Saved to ' : 'Transcript saved to ') + saved.artifactId);
      }
    } catch (reason) { setResult(reason.message); }
    finally { inFlight.current = false; setBusy(''); }
  }
  const total = Math.max(1, range[1] - range[0]);
  // Short ruler labels, as in the mockup, always distinct: 0s, 55s, 1m 50s ...
  const ticks = rulerLabels(total);
  // The bottom panel's Checks tab reads the same function, so both views always report the same checks.
  const checks = history && <div className="inspector-checks"><h3>Run checks</h3><ChecksList checks={runChecks({ run, history, connected })} /></div>;
  // The target header has two actions; the local trace file (ADR-0006) stays one click away under the checks.
  const save = <button className="inspector-save" disabled={!!busy} onClick={() => action('telemetry')}>Save trace</button>;
  return <section className="run-inspector" aria-label="Run Inspector">
    <header><div className="inspector-title"><strong>{runTitle(run.goal)}</strong>
      <code title={run.runId}>{run.runId.slice(0, 14)}</code><Status run={run} /></div>
      <div className="inspector-actions">
        <button disabled={!!busy} onClick={() => action('replay')}>Replay with fake agents</button>
        <button data-command="run.export" disabled={!!busy} onClick={() => action('export')}>Export transcript</button></div></header>
    {(busy || result) && <output>{busy ? 'Working…' : result}</output>}
    <Stats stats={stats} />
    {error && <p role="alert">{error} <button onClick={() => refresh.current.request()}>Retry</button></p>}
    {!error && !rows.length && <p className="muted">{spans === null ? 'Loading trace…' : 'No spans recorded.'}</p>}
    {!!rows.length && <div className="inspector-columns">
      <div className="span-table">
        <div className="span-head" aria-hidden="true"><span>Span</span><span className="span-ticks">{ticks.map((tick, i) => <i key={i}>{tick}</i>)}</span>
          <span>Tokens</span><span>Cost</span></div>
        <div className="span-list" role="tree" aria-label="Spans" ref={viewport} onKeyDown={keyDown}>
          <div style={{ height: virtual.getTotalSize(), position: 'relative' }}>{virtual.getVirtualItems().map(item => {
            const { span, depth } = shown[item.index];
            const summary = spanSummary(span);
            const timing = spanTiming(span, ...range);
            const parent = tree.children.has(span.spanId);
            return <button key={span.spanId} role="treeitem" data-span-id={span.spanId} aria-level={depth + 1} aria-selected={span === selectedSpan}
              aria-expanded={parent ? !collapsed.has(span.spanId) : undefined} tabIndex={span === selectedSpan ? 0 : -1}
              style={{ transform: `translateY(${item.start - margin}px)`, '--span-depth': Math.min(depth, 8) }}
              onClick={() => select(span.spanId)} onDoubleClick={() => parent && toggle(span.spanId, collapsed.has(span.spanId))}>
              <span className="span-caption">{parent ? <span className="span-twisty" aria-hidden="true">{collapsed.has(span.spanId) ? '▸' : '▾'}</span>
                : <span className="span-twisty" />}<span className={'span-kind kind-' + summary.kind}>{summary.kind}</span>
                <span className="span-label" title={summary.attrs['rolecrew.reply_issue']}>{summary.attrs['rolecrew.reply_issue'] ||
                  <>{spanNames[span.name] || span.name}{summary.agent && <small> · {summary.agent}</small>}</>}</span></span>
              <span className="span-track" aria-label={'Starts at ' + durationText(Math.round(timing.offset * total / 100)) + ', '
                + durationText(timing.duration)}><i style={{ left: timing.offset + '%', width: timing.width + '%' }} /></span>
              <span className="span-measure">{summary.tokens == null ? '·' : compact.format(summary.tokens)}</span>
              <span className="span-measure">{summary.cost == null ? '·' : '$' + summary.cost}</span></button>;
          })}</div></div>
        {checks}{save}
      </div>
      <SpanDetails key={selectedSpan.spanId} span={selectedSpan} client={client} pane={pane} /></div>}
    {!rows.length && <div>{checks}{save}</div>}
  </section>;
}
