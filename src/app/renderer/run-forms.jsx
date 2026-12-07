import React, { useEffect, useState } from 'react';
import { Icon } from '../design/Icon.js';
import { headerActions } from './run-end-model.mjs';

const errorText = error => error?.message || 'The request could not be completed.';
export function RunPreview({ run, client, refresh }) {
  const [preview, setPreview] = useState(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const [attempt, setAttempt] = useState(0);
  useEffect(() => {
    let cancelled = false;
    if (run.state !== 'awaiting_approval') return;
    setPreview(null); setError('');
    client.request('preview.get', { previewId: run.runId }).then(value => {
      if (!cancelled) setPreview(value); }, error => { if (!cancelled) setError(errorText(error)); });
    return () => { cancelled = true; };
  }, [run.runId, run.state, client, attempt]);
  if (run.state !== 'awaiting_approval') return null;
  async function approve() {
    if (busy || !preview?.packet || !preview?.consentScope) return;
    setBusy(true); setError('');
    try {
      await client.request('approvals.decide', { approvalId: preview.previewId, decision: 'approve', note: preview.consentScope });
      await refresh();
    } catch (error) { setError(errorText(error)); }
    finally { setBusy(false); }
  }
  return <section className="dispatch-preview" aria-label="Dispatch approval">
    <div className="section-heading"><Icon name="waiting" /><h2>Review before this run starts</h2></div>
    {error && <p role="alert" className="error">{error}</p>}
    {!preview ? <><p role="status">{error ? 'Preview unavailable.' : 'Loading the dispatch preview…'}</p>{error && <button
      onClick={() => setAttempt(value => value + 1)}>Retry preview</button>}</>
      : <><dl className="preview-meta"><dt>Provider / model</dt><dd>{preview.provider} / {preview.model}</dd>
        <dt>Destination</dt><dd>{preview.endpoint || 'Not provided'}</dd><dt>Estimate</dt>
          <dd>{preview.estTokensIn} input · {preview.estTokensOut} output tokens · {preview.estUsd == null
            ? 'Price unknown' : `$${preview.estUsd} est.`}</dd></dl>
        <details open><summary>Exactly what will be sent</summary>
          <pre>{typeof preview.packet === 'string' ? preview.packet : JSON.stringify(preview.packet, null, 2)}</pre></details>
        <details><summary>Consent scope</summary><pre>{preview.consentScope || 'Consent scope unavailable'}</pre></details>
        <p className="muted">Approve exactly this text and destination for this run.</p>
        <button className="primary" onClick={approve}
          disabled={busy || !preview.packet || !preview.consentScope} aria-busy={busy}>Approve and start</button></>}
  </section>;
}
export function RunControls({ run, client, refresh, confirmStop: askFirst = true, onAgain, onApproval }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [saved, setSaved] = useState('');
  const [confirmStop, setConfirmStop] = useState(false);
  async function act(method) {
    if (busy) return;
    setBusy(true); setError(''); setSaved('');
    try {
      const result = await client.request(method, { runId: run.runId });
      if (method === 'runs.export') setSaved('Transcript saved to ' + result.artifactId);
      else { setConfirmStop(false); await refresh(); }
    } catch (error) { setError(errorText(error)); }
    finally { setBusy(false); }
  }
  // The actions fit the run state; a button is disabled only while a request is in flight.
  const buttons = {
    pause: <button data-command="run.pause" disabled={busy} aria-busy={busy} onClick={() => act('runs.pause')}>Pause</button>,
    resume: <button data-command="run.pause" disabled={busy} aria-busy={busy} onClick={() => act('runs.resume')}>Resume</button>,
    stop: <button data-command="run.stop" disabled={busy} onClick={() => askFirst ? setConfirmStop(true) : act('runs.stop')}>Stop run</button>,
    approval: <button className="primary" onClick={onApproval}>Open approval</button>,
    export: <button data-command="run.export" disabled={busy} aria-busy={busy} onClick={() => act('runs.export')}>Export transcript</button>,
    again: <button onClick={onAgain}>Run again</button>
  };
  return <div className="run-controls"><div className="control-buttons">
    {headerActions(run).map(name => React.cloneElement(buttons[name], { key: name, 'data-action': name }))}</div>
    {saved && <p role="status" className="muted">{saved}</p>}
    {confirmStop && <div className="stop-confirm" role="group" aria-label="Confirm stop">
      <p>Stop this run? Work already completed will remain recorded.</p>
        <button className="danger" disabled={busy} onClick={() => act('runs.stop')}>Confirm stop</button>
          <button disabled={busy} onClick={() => setConfirmStop(false)}>Keep running</button></div>}
    {error && <p role="alert" className="error">{error}</p>}</div>;
}
