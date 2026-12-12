import React, { useCallback, useEffect, useRef, useState } from 'react';
import { ProviderMark } from '../../design/ProviderMark.js';
import { checkLine } from './models-model.mjs';
import { applyPullEvents, formatBytes, formatDate, isInstalled, percent, validModelName } from './local-model.mjs';
import recommended from './recommended.json';

const errorText = error => error?.message || 'The request could not be completed.';

function Download({ model, pull, onCancel, onRetry }) {
  const value = percent(pull);
  if (pull.phase === 'failed') {
    const cancelled = pull.code === 'pull.cancelled';
    return <li className="download" data-model={model} role={cancelled ? 'status' : 'alert'}>
      <strong>{model}</strong> <span className={cancelled ? 'muted' : 'error'}>{pull.message}</span>
      {!cancelled && <button onClick={() => onRetry(model)}>Try again</button>}</li>;
  }
  return <li className="download" data-model={model}>
    <strong>{model}</strong> <span className="muted">{pull.status || 'Starting download'}{value != null ? ` · ${value}%` : ''}</span>
    <progress aria-label={'Download of ' + model} max="100" value={value ?? undefined} />
    <button onClick={() => onCancel(model)}>Cancel</button></li>;
}

export function LocalModels({ client, connected, onChanged }) {
  const [status, setStatus] = useState(null);
  const [pulls, setPulls] = useState({});
  const [name, setName] = useState('');
  const [error, setError] = useState('');
  const [confirm, setConfirm] = useState(null);
  const [refreshing, setRefreshing] = useState(false);
  const loads = useRef(0); // loads in flight: an early finish must not clear the note while a later one runs
  const since = useRef(new Date().toISOString());
  const load = useCallback(async () => {
    loads.current++; setRefreshing(true);
    try { setStatus(await client.request('ollama.list', {})); setError(''); } catch (reason) { setError(errorText(reason)); }
    finally { setRefreshing(--loads.current > 0); }
  }, [client]);
  // The core keeps its last Ollama result, so the tab shows it at once while the live check runs.
  useEffect(() => {
    if (!connected) return;
    client.request('ollama.last', {}).then(last => { if (last.checkedAt) setStatus(current => current ?? last); }, () => {});
    load();
  }, [connected, load]);
  // Download progress arrives as events on the profile stream; only this session's events count.
  useEffect(() => {
    let active = true, subscription;
    const detach = window.rolecrew.subscribe(batch => {
      if (!active || batch?.params?.runId !== 'profile') return;
      setPulls(previous => applyPullEvents(previous, batch.params.events, since.current));
      if (batch.params.events.some(item => item.type === 'model.pull_completed' || item.type === 'model.removed')) { load(); onChanged?.(); }
    });
    client.request('events.subscribe', { runId: 'profile', afterSeq: 0 }).then(result => { subscription = result; }, () => {});
    return () => { active = false; detach(); if (subscription) client.request('events.unsubscribe', subscription).catch(() => {}); };
  }, [client, load, onChanged]);
  async function start(model) {
    const target = model.trim();
    if (!validModelName(target)) return setError('Use a model name such as llama3.2:3b.');
    setError(''); setName('');
    setPulls(previous => ({ ...previous, [target]: { phase: 'downloading', status: 'Starting download' } }));
    try { await client.request('ollama.pull', { model: target }); }
    catch (reason) {
      const failed = { phase: 'failed', code: 'pull.failed', message: errorText(reason) };
      setPulls(previous => previous[target]?.phase === 'failed' ? previous : { ...previous, [target]: failed });
    }
  }
  const cancel = model => client.request('ollama.cancelPull', { model }).catch(reason => setError(errorText(reason)));
  async function remove(model) {
    setConfirm(null);
    try { await client.request('ollama.remove', { model }); await load(); onChanged?.(); } catch (reason) { setError(errorText(reason)); }
  }
  const installed = status?.models ?? [];
  const downloads = Object.entries(pulls).filter(([, pull]) => pull.phase !== 'done');
  const busy = model => pulls[model]?.phase === 'downloading';
  return <section className="local-models" aria-label="Local models">
    {status === null && !error && <p role="status" className="muted">Checking Ollama…</p>}
    {status && <p role="status" className="muted check-age">{checkLine(status.checkedAt, refreshing)}</p>}
    {status && <div className={'ollama-status ' + (status.running ? 'running' : 'stopped')} role="status">
      <ProviderMark provider="ollama" size={24} decorative />
      <div><strong>{status.running ? 'Ollama is running' : 'Ollama is not running'}</strong>
        <p className="muted">{status.running ? `Version ${status.version ?? 'unknown'} at ${status.endpoint}` : status.message}</p></div>
      {!status.running && <button onClick={load}>Retry</button>}</div>}
    {error && <p role="alert" className="error">{error}</p>}
    <h2 className="models-heading">Installed models</h2>
    {status?.running && installed.length === 0 && <p className="muted">No models installed yet. Download one below.</p>}
    {installed.length > 0 && <table aria-label="Installed models"><thead><tr><th>Model</th><th>Family</th><th>Size on disk</th><th>Quantization</th>
      <th>Updated</th><th><span className="sr-only">Actions</span></th></tr></thead>
      <tbody>{installed.map(item => <tr key={item.model} data-installed={item.model}>
        <td><span className="model-name"><ProviderMark provider="ollama" size={16} decorative />{item.model}</span></td>
        <td>{item.family ?? 'Unknown'}{item.parameterSize ? ` · ${item.parameterSize}` : ''}</td><td>{formatBytes(item.sizeBytes)}</td>
        <td>{item.quantization ?? 'Unknown'}</td><td>{formatDate(item.modifiedAt)}</td>
        <td>{confirm === item.model ? <><span>Remove {item.model}?</span>
          <button className="danger" onClick={() => remove(item.model)}>Confirm remove</button>{' '}
          <button onClick={() => setConfirm(null)}>Keep</button></> : <button disabled={busy(item.model)} aria-label={'Remove ' + item.model}
          onClick={() => setConfirm(item.model)}>Remove</button>}</td></tr>)}</tbody></table>}
    <h2 className="models-heading">Download a model</h2>
    <form className="download-form" onSubmit={event => { event.preventDefault(); start(name); }}>
      <label>Model name<input value={name} onChange={event => setName(event.target.value)} placeholder="llama3.2:3b" autoComplete="off"
        spellCheck="false" /></label>
      <button className="primary" type="submit" disabled={!name.trim() || !status?.running}>Download</button></form>
    {downloads.length > 0 && <ul className="downloads" aria-label="Downloads">{downloads.map(([model, pull]) =>
      <Download key={model} model={model} pull={pull} onCancel={cancel} onRetry={start} />)}</ul>}
    <ul className="recommended" aria-label="Recommended models">{recommended.map(item => <li key={item.model}>
      <div><strong>{item.label}</strong> <span className="muted">{item.model} · about {formatBytes(item.sizeBytes)}</span>
        <p className="muted">{item.note}</p></div>
      <button disabled={!status?.running || isInstalled(item.model, installed) || busy(item.model)} onClick={() => start(item.model)}
        aria-label={'Download ' + item.model}>{isInstalled(item.model, installed) ? 'Installed' : 'Download'}</button></li>)}</ul>
  </section>;
}
