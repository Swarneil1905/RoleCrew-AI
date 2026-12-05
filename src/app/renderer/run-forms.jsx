import React, { useEffect, useState } from 'react';
import { Icon } from '../design/Icon.js';

const errorText = error => error?.message || 'The request could not be completed.';
const crewNames = new Map([['analyst-debate', 'Analyst debate'], ['bug-fix', 'Bug fix'], ['writer-critic', 'Writer + critic']]);
export function NewRun({ client, connected, onCreated, defaultWorkspace = '' }) {
  const [model, setModel] = useState('');
  const [crews, setCrews] = useState([]);
  const [crewFile, setCrewFile] = useState('');
  const [crewError, setCrewError] = useState('');
  useEffect(() => {
    if (!connected) return;
    setCrewError('');
    let active = true;
    client.request('crews.catalog', {}).then(result => {
      if (active) setCrews(result.crewIds);
    }, reason => { if (active) setCrewError(errorText(reason)); });
    return () => { active = false; };
  }, [client, connected]);
  const [goal, setGoal] = useState('');
  const [workspace, setWorkspace] = useState(defaultWorkspace);
  useEffect(() => setWorkspace(current => current || defaultWorkspace), [defaultWorkspace]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  async function preview(event) {
    event.preventDefault();
    if (busy) return;
    setBusy(true); setError('');
    try {
      const result = await client.request('runs.start', { crewId: `ollama:${model.trim()}`, ...(crewFile
        && { crewFile }), workspaceId: workspace.trim(), goal: goal.trim() });
      onCreated(result);
    } catch (error) { setError(errorText(error)); }
    finally { setBusy(false); }
  }
  return <div className="welcome-content">
    <div className="eyebrow">YOUR LOCAL WORKBENCH</div><h1>RoleCrew AI</h1>
    <p className="welcome-lede">Give your agent a clear goal.<br />Review what gets sent, then let it work.</p>
    <form className="new-run" onSubmit={preview} aria-label="New Ollama run">
      <div className="section-heading"><Icon name="runs" /><h2>Start with a local run</h2><span className="badge">OLLAMA</span></div>
      <p className="muted">Use an installed Ollama model. You will review the dispatch before it runs.</p>
      <div className="field-grid">
        <label>Model<input required value={model} onChange={event => setModel(event.target.value)}
          placeholder="Enter an installed model name" autoComplete="off" /></label>
      <label>Workspace<input required value={workspace} onChange={event => setWorkspace(event.target.value)}
        placeholder="Enter your workspace path or label" autoComplete="off" /></label></div>
      {crews.includes('analyst-debate') && <button type="button" aria-pressed={crewFile === 'analyst-debate'}
        onClick={() => setCrewFile('analyst-debate')}>Analyst debate</button>}
      {crews.length > 0 && <label>Crew<select value={crewFile} onChange={event => setCrewFile(event.target.value)}>
        <option value="">Single agent</option>{crews.map(id => <option value={id} key={id}>{crewNames.get(id) || id}</option>)}
      </select></label>}
      {crewError && <p role="status" className="muted">Couldn’t load saved crews. {crewError}</p>}
      <label>Goal<textarea required rows={4} value={goal} onChange={event => setGoal(event.target.value)}
        placeholder="What would you like your agent to do?" /></label>
      {error && <p className="error" role="alert">{error}</p>}
      <div className="form-footer"><span className="muted">No files are sent by this text-only run.</span>
        <button className="primary" disabled={busy || !model.trim() || !workspace.trim() || !goal.trim()}
          aria-busy={busy}>Preview run <span aria-hidden="true">→</span></button></div>
    </form>
    <div className="welcome-tips"><span><kbd>Ctrl+B</kbd> Sidebar</span><span><kbd>Ctrl+J</kbd> Bottom panel</span><span><kbd>F6</kbd> Next region</span></div>
  </div>;
}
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
        <details open><summary>Exact packet to be sent</summary>
          <pre>{typeof preview.packet === 'string' ? preview.packet : JSON.stringify(preview.packet, null, 2)}</pre></details>
        <details><summary>Consent scope</summary><pre>{preview.consentScope || 'Consent scope unavailable'}</pre></details>
        <p className="muted">Approve this exact packet and destination for this run.</p>
        <button className="primary" onClick={approve}
          disabled={busy || !preview.packet || !preview.consentScope} aria-busy={busy}>Approve and start</button></>}
  </section>;
}
export function RunControls({ run, client, refresh, confirmStop: askFirst = true }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [confirmStop, setConfirmStop] = useState(false);
  async function act(method) {
    if (busy) return;
    setBusy(true); setError('');
    try { await client.request(method, { runId: run.runId }); setConfirmStop(false); await refresh(); }
    catch (error) { setError(errorText(error)); }
    finally { setBusy(false); }
  }
  const paused = run?.state === 'paused';
  const canPause = run?.state === 'running' || paused;
  const canStop = run && !['completed', 'failed', 'cancelled'].includes(run.state);
  return <div className="run-controls"><div className="control-buttons">
    <button data-command="run.pause" disabled={busy || !canPause} aria-busy={busy}
      onClick={() => act(paused ? 'runs.resume' : 'runs.pause')}>{paused ? 'Resume' : 'Pause'}</button>
      <button data-command="run.stop" disabled={busy || !canStop} onClick={() => askFirst ? setConfirmStop(true) : act('runs.stop')}>Stop run</button></div>
    {confirmStop && <div className="stop-confirm" role="group" aria-label="Confirm stop">
      <p>Stop this run? Work already completed will remain recorded.</p>
        <button className="danger" disabled={busy} onClick={() => act('runs.stop')}>Confirm stop</button>
          <button disabled={busy} onClick={() => setConfirmStop(false)}>Keep running</button></div>}
    {error && <p role="alert" className="error">{error}</p>}</div>;
}
export function Connections({ client }) {
  const [connected, setConnected] = useState(false);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  async function test() {
    setBusy(true); setError('');
    try { await client.request('system.ping', {}); setConnected(true); }
    catch (error) { setConnected(false); setError(errorText(error)); }
    finally { setBusy(false); }
  }
  return <div className="detail-content"><div className="eyebrow">ENVIRONMENT</div><h1>Connections</h1>
    <p>Check the connection between this desktop and the local core.</p><button onClick={test} disabled={busy} aria-busy={busy}>Test core connection</button>
    {error && <p role="alert" className="error">{error}</p>}
    {connected && <div className="connection-row" role="status"><Icon name="done" /><strong>Core connected</strong><span>The local core responded.</span></div>}
    <div className="connection-row"><Icon name="idle" /><strong>Ollama · Not checked</strong>
      <span>Ollama reachability is checked when an approved run is dispatched.</span></div>
  </div>;
}


