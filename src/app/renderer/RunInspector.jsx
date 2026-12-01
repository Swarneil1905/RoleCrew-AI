import React, {useEffect, useMemo, useRef, useState} from 'react';
import {traceRefresh, traceRange, spanTiming, traceRows} from './inspector-model.mjs';
import './run-inspector.css';

const spanNames = {invoke_agent:'Agent turn', chat:'Model call', execute_tool:'Tool call', handoff:'Handoff', approval:'Approval'};
const clock = new Intl.DateTimeFormat(undefined, {hour:'2-digit', minute:'2-digit', second:'2-digit'});
const number = new Intl.NumberFormat();
const pageSize = 32;
function durationText(ms) {
  if (ms === null) return 'Open';
  return ms < 1000 ? ms + ' ms' : number.format(ms / 1000) + ' s';
}

function Payload({client, field, id, label}) {
  const [value, setValue] = useState(null);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);
  async function read() {
    setLoading(true); setError('');
    try {
      const result = await client.request('inspector.blob', {[field]:id});
      setValue(result.content);
    } catch (reason) { setError(reason.message); }
    finally { setLoading(false); }
  }
  return <div><button type="button" disabled={loading} aria-expanded={value !== null} onClick={() => value !== null ? setValue(null) : read()}>
    {loading ? 'Loading…' : value !== null ? 'Hide ' + label : 'View ' + label}</button>
    {value !== null && <pre aria-label={label}>{value}</pre>}{error && <p role="alert">{error}</p>}</div>;
}

function SpanDetails({span, client}) {
  const attrs = Object.fromEntries((span.attributes || []).map(({key,value}) => [key,value]));
  const events = span.events || [];
  const [eventPage, setEventPage] = useState(0);
  const start = Math.min(eventPage, Math.max(0,Math.ceil(events.length / pageSize)-1))*pageSize;
  return <section className="span-details" aria-label="Span details">
    <h3>{spanNames[span.name] || span.name}</h3>
    <p className="muted">{clock.format(Date.parse(span.startedAt))} · {span.endedAt
      ? durationText(Date.parse(span.endedAt)-Date.parse(span.startedAt)) : 'Open'}</p>
    {Object.keys(attrs).length > 0 && <dl>{Object.entries(attrs).map(([key,value]) =>
      <React.Fragment key={key}><dt>{key}</dt><dd>{String(value)}</dd></React.Fragment>)}</dl>}
    {attrs['rolecrew.preview.id'] && <Payload client={client} field="previewId" id={attrs['rolecrew.preview.id']} label="packet" />}
    {attrs['rolecrew.artifact.hash'] && <Payload client={client} field="hash" id={attrs['rolecrew.artifact.hash']} label="returned artifact" />}
    <h4>Recorded events</h4>
    {events.length ? <ol>{events.slice(start,start+pageSize).map(event =>
      <li key={event.seq}>
        <code>#{event.seq}</code> {event.type} <time dateTime={event.at}>{clock.format(Date.parse(event.at))}</time></li>)}</ol> : <p>No events recorded.</p>}
    {events.length > pageSize && <nav aria-label="Event pages"><button disabled={!start} onClick={() => setEventPage(start/pageSize-1)}>Previous</button>
      <span>{start+1}–{Math.min(start+pageSize,events.length)} of {events.length}</span>
      <button disabled={start+pageSize >= events.length} onClick={() => setEventPage(start/pageSize+1)}>Next</button></nav>}
  </section>;
}

export function RunInspector({run, client, focusSeq, focusSpan}) {
  const [spans, setSpans] = useState(null);
  const [error, setError] = useState('');
  const refresh = useRef(null);
  const [selected, setSelected] = useState(null);
  const [spanPage, setSpanPage] = useState(0);
  const [busy, setBusy] = useState('');
  const [result, setResult] = useState('');
  const inFlight = useRef(false);
  useEffect(() => {
    const subscription = traceRefresh(client, run.runId, data => {
      setSpans(data);
      setError('');
    }, reason => setError(reason.message));
    refresh.current = subscription;
    return () => subscription.stop();
  }, [client, run.runId]);
  useEffect(() => { refresh.current.request(); }, [client, run.runId, run.lastSeq]);
  const rows = useMemo(() => traceRows(spans || []), [spans]);
  // A thread handoff links here by the sequence of its start event; select that span once and focus it.
  const focused = useRef(null), list = useRef(null), pendingFocus = useRef(null);
  // The bottom panel links to an exact span by id.
  useEffect(() => {
    const link = focusSpan ? 'span:' + focusSpan : focusSeq;
    if (!link || focused.current === link || !rows.length) return;
    const has = row => row.span.events?.some(event => event.seq === focusSeq);
    const handoff = focusSpan ? -1 : rows.findIndex(row => row.span.name === 'handoff' && has(row));
    const index = focusSpan ? rows.findIndex(row => row.span.spanId === focusSpan) : handoff >= 0 ? handoff : rows.findIndex(has);
    if (index < 0) return;
    focused.current = link;
    setSelected(rows[index].span.spanId);
    setSpanPage(Math.floor(index / pageSize));
    pendingFocus.current = rows[index].span.spanId;
  }, [focusSeq, focusSpan, rows]);
  useEffect(() => {
    const target = pendingFocus.current && list.current?.querySelector(`[data-span-id="${CSS.escape(pendingFocus.current)}"]`);
    if (target) { pendingFocus.current = null; target.focus(); }
  });
  const selectedSpan = rows.find(row => row.span.spanId === selected)?.span || rows[0]?.span;
  const range = useMemo(() => traceRange(spans || []), [spans]);
  async function action(kind) {
    if (inFlight.current) return;
    inFlight.current = true;
    setBusy(kind); setResult('');
    try {
      if (kind === 'telemetry') {
        const saved = await client.request('inspector.spans', {runId:run.runId,writeLocalFile:true});
        setResult('Trace saved to ' + saved.localFile);
      } else {
        const replay = kind === 'replay';
        const saved = await client.request('runs.export', replay ? {runId:run.runId,replay:true} : {runId:run.runId});
        setResult((replay ? 'Replayed ' + saved.replayedTurns + ' turns locally. Saved to ' : 'Transcript saved to ') + saved.artifactId);
      }
    } catch (reason) { setResult(reason.message); }
    finally { inFlight.current = false; setBusy(''); }
  }
  const page = Math.min(spanPage,Math.max(0,Math.ceil(rows.length/pageSize)-1));
  const start = page*pageSize;
  return <section className="run-inspector" aria-label="Run Inspector">
    <header><h2>Run Inspector</h2><div className="inspector-actions">
      <button data-command="run.export" disabled={!!busy} onClick={() => action('export')}>Export transcript</button>
      <button disabled={!!busy} onClick={() => action('replay')}>Replay with fake agents</button>
      <button disabled={!!busy} onClick={() => action('telemetry')}>Save trace</button></div></header>
    {(busy || result) && <output>{busy ? 'Working…' : result}</output>}
    {error && <p role="alert">{error} <button onClick={() => refresh.current.request()}>Retry</button></p>}
    {!error && !rows.length && <p className="muted">{spans === null ? 'Loading trace…' : 'No spans recorded.'}</p>}
    {!!rows.length && <div className="inspector-columns"><section aria-label="Span timeline"><div className="inspector-ruler"><span>Timeline</span>
      <span>{durationText(range[1]-range[0])}</span></div><ol className="span-list" ref={list}>
      {rows.slice(start,start+pageSize).map(({span,depth}) => {
        const timing = spanTiming(span,...range);
        const attrs = Object.fromEntries((span.attributes || []).map(a=>[a.key,a.value]));
        const actor = attrs['gen_ai.tool.name'] || attrs['gen_ai.agent.id'] || attrs['gen_ai.request.model'];
        const usage = ['gen_ai.usage.input_tokens','gen_ai.usage.output_tokens'].filter(key=>attrs[key]!=null);
        return <li key={span.spanId}><button data-span-id={span.spanId} aria-pressed={span === selectedSpan} onClick={() => setSelected(span.spanId)}
          style={{'--span-depth':Math.min(depth,6)}}>
          <span className="span-caption">{spanNames[span.name] || span.name}{actor && <small>{actor}</small>}</span>
          <span className="span-track" aria-hidden="true"><i style={{left:timing.offset+'%',width:timing.width+'%'}}/></span>
          <span className="span-measures">{durationText(timing.duration)}{usage.length>0
            && <small>{usage.map(key=>number.format(Number(attrs[key]))).join(' / ')} tokens</small>}
          {attrs['rolecrew.cost.usd'] != null && <small>${attrs['rolecrew.cost.usd']}</small>}</span></button></li>;
      })}</ol>
      {rows.length > pageSize && <nav aria-label="Span pages"><button disabled={!page} onClick={()=>setSpanPage(page-1)}>Previous</button>
        <span>{start+1}–{Math.min(start+pageSize,rows.length)} of {rows.length}</span>
          <button disabled={start+pageSize>=rows.length} onClick={()=>setSpanPage(page+1)}>Next</button></nav>}
      </section><SpanDetails key={selectedSpan.spanId} span={selectedSpan} client={client}/></div>}
  </section>;
}
