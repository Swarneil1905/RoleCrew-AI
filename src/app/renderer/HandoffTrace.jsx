import React, { useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';

export function ArtifactDetails({ record, readArtifact, openTrace }) {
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
    <pre style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{kind === 'report'
      ? [body.summary, ...body.findings].join('\n') : JSON.stringify(body, null, 2)}</pre>
    <button className="handoff-trace-link" type="button" aria-haspopup="dialog"
      onClick={event => openTrace(trace, event.currentTarget)}>View trace · events {trace.fromSeq}–{trace.toSeq}</button></section>;
}
export function TraceDialog({ trace, events, close }) {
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
