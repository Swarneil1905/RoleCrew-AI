import React, { useRef, useState } from 'react';
import { ProviderMark } from '../../design/ProviderMark.js';
import { cloudNotice, crewsUsing, keyNote, removeQuestion, testLine } from './models-model.mjs';

const errorText = error => error?.message || 'The request could not be completed.';

// The key field is write-only: its value goes to the core in one request and is cleared at once; no saved key is ever read back.
export function ProviderDetail({ provider, connection, test, client, onChanged, onTested }) {
  const [endpoint, setEndpoint] = useState(connection?.endpoint ?? provider.endpoint);
  const [key, setKey] = useState('');
  const [replacing, setReplacing] = useState(false);
  const [removing, setRemoving] = useState(null);
  const [busy, setBusy] = useState(false);
  const [testing, setTesting] = useState(false);
  const [error, setError] = useState('');
  const heading = useRef(null);
  const cloud = provider.location === 'cloud';
  const note = keyNote(connection);
  async function run(task) {
    if (busy) return;
    setBusy(true); setError('');
    try { await task(); } catch (reason) { setKey(''); setError(errorText(reason)); } finally { setBusy(false); }
  }
  const check = async () => {
    setTesting(true);
    onTested(provider.id, null); // a failed request must not leave the last result on screen
    try {
      const started = performance.now();
      const result = await client.request('connections.test', { connectionId: provider.id });
      onTested(provider.id, { ...result, ms: Math.round(performance.now() - started) });
      await onChanged(); // a good test refreshes the provider's model list
    } finally { setTesting(false); }
  };
  const save = event => { event.preventDefault(); run(async () => {
    if (!connection) await client.request('connections.add', { provider: provider.id, endpoint: endpoint.trim(), label: provider.name });
    if (cloud && key) { const secret = key; setKey(''); await client.request('connections.setKey', { connectionId: provider.id, key: secret }); }
    setReplacing(false);
    await onChanged();
    await check();
  }); };
  const askRemove = () => run(async () => {
    setKey(''); setReplacing(false);
    const using = await Promise.all([client.request('crews.list', {}), client.request('crews.catalog', {})])
      .then(([list, catalog]) => crewsUsing(provider.id, list.crews, catalog.agentModels), () => null);
    setRemoving(removeQuestion(provider.name, using));
  });
  const remove = () => run(async () => {
    await client.request('connections.remove', { connectionId: provider.id });
    setRemoving(null);
    heading.current.focus(); // the pressed button is gone
    onTested(provider.id, null);
    await onChanged();
  });
  const showKey = cloud && (!connection?.credentialStored || replacing);
  return <section className="provider-detail" aria-label={provider.name}>
    <header><ProviderMark provider={provider.id} size={24} decorative /><div>
      <h2 ref={heading} tabIndex={-1}>{provider.name}</h2><p className="muted">{provider.about}</p></div></header>
    <form onSubmit={save}>
      <div className="provider-fields">
        <label>Endpoint<input value={endpoint} onChange={event => setEndpoint(event.target.value)} readOnly={!!connection} autoComplete="off" /></label>
        {showKey && <label>API key<input type="password" value={key} onChange={event => setKey(event.target.value)} autoComplete="off"
          spellCheck="false" placeholder={replacing ? 'Paste the new key' : 'Paste your key'} /></label>}
        {note && !replacing && <div className="saved-key"><label>API key<input value="Saved and hidden" readOnly /></label>
          <button type="button" aria-label="Replace key" onClick={() => setReplacing(true)}>Replace</button>
          <p className="key-note">{note}. It is never shown again.</p></div>}
      </div>
      {connection && provider.id !== 'ollama' && <p className="muted">To use another endpoint, remove {provider.name} and set it up again.</p>}
      <div className="provider-actions">
        {(!connection || showKey) && <button className="primary" type="submit" disabled={busy || (cloud && !key)}>
          {connection ? 'Save key' : cloud ? 'Save and test' : 'Add and test'}</button>}
        {replacing && <button type="button" onClick={() => { setReplacing(false); setKey(''); }}>Keep current key</button>}
        {connection && <button type="button" disabled={busy} onClick={() => run(check)}>Test connection</button>}
        <span role="status" className={'test-line ' + (!testing && test && !test.reachable ? 'error' : 'muted')}>
          {connection ? testLine(testing, test) : ''}</span>
        {connection && provider.id !== 'ollama' && !removing &&
          <button type="button" className="danger provider-remove" disabled={busy} onClick={askRemove}>Remove</button>}
      </div>
      {removing && <div className="provider-confirm"><p>{removing}</p>
        <button type="button" className="danger" disabled={busy} onClick={remove}>Confirm remove</button>
        <button type="button" autoFocus onClick={() => setRemoving(null)}>Keep</button></div>}
      {error && <p role="alert" className="error">{error}</p>}
    </form>
    {cloudNotice(provider) && <p className="provider-note">{cloudNotice(provider)}
      {provider.id === 'openrouter' && ' One OpenRouter key reaches models from many providers, and OpenRouter bills you for them.'}</p>}
  </section>;
}
