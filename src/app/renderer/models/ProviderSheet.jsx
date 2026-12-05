import React, { useEffect, useRef, useState } from 'react';
import { ProviderMark } from '../../design/ProviderMark.js';
import { cloudNotice, keyNote } from './models-model.mjs';

const errorText = error => error?.message || 'The request could not be completed.';

// The key field is write-only: its value goes to the core in one request and is cleared at once; no saved key is ever read back.
export function ProviderSheet({ provider, connection, test, client, onChanged, onTested, onClose }) {
  const dialog = useRef(null);
  const [endpoint, setEndpoint] = useState(connection?.endpoint ?? provider.endpoint);
  const [key, setKey] = useState('');
  const [replacing, setReplacing] = useState(false);
  const [confirmRemove, setConfirmRemove] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const cloud = provider.location === 'cloud';
  const note = keyNote(connection);
  useEffect(() => { dialog.current?.showModal(); }, []);
  async function run(task) {
    if (busy) return;
    setBusy(true); setError('');
    try { await task(); } catch (reason) { setError(errorText(reason)); } finally { setBusy(false); }
  }
  const check = async () => {
    onTested(provider.id, await client.request('connections.test', { connectionId: provider.id }));
    await onChanged(); // a good test refreshes the provider's model list
  };
  const save = event => { event.preventDefault(); run(async () => {
    if (!connection) await client.request('connections.add', { provider: provider.id, endpoint: endpoint.trim(), label: provider.name });
    if (cloud && key) { const secret = key; setKey(''); await client.request('connections.setKey', { connectionId: provider.id, key: secret }); }
    setReplacing(false);
    await onChanged();
    await check();
  }); };
  const remove = () => run(async () => {
    await client.request('connections.remove', { connectionId: provider.id });
    onTested(provider.id, null);
    await onChanged();
    onClose();
  });
  const showKey = cloud && (!connection?.credentialStored || replacing);
  return <dialog ref={dialog} className="provider-sheet" aria-label={'Set up ' + provider.name} onClose={onClose}
    onMouseDown={event => { if (event.target === dialog.current) dialog.current.close(); }}>
    <form onSubmit={save}>
      <h2><ProviderMark provider={provider.id} size={24} decorative />{provider.name}</h2>
      {provider.id === 'openrouter' && <p className="muted">One OpenRouter key reaches models from many providers. OpenRouter bills you, not each provider.</p>}
      <label>Endpoint<input value={endpoint} onChange={event => setEndpoint(event.target.value)} readOnly={!!connection} autoComplete="off" /></label>
      {connection && <p className="muted">To use another endpoint, remove {provider.name} and set it up again.</p>}
      {note && !replacing && <p className="key-note">{note}</p>}
      {showKey && <label>API key<input type="password" value={key} onChange={event => setKey(event.target.value)} autoComplete="off"
        spellCheck="false" placeholder={replacing ? 'Paste the new key' : 'Paste your key'} /></label>}
      {cloudNotice(provider) && <p className="muted">{cloudNotice(provider)}</p>}
      {test && <p role="status" className={test.reachable ? 'test-ok' : 'error'}>{test.message}</p>}
      {error && <p role="alert" className="error">{error}</p>}
      <div className="sheet-actions">
        {(!connection || showKey) && <button className="primary" type="submit" disabled={busy || (cloud && !key && !connection)}>
          {connection ? 'Save key' : cloud ? 'Save and test' : 'Add and test'}</button>}
        {connection && <button type="button" disabled={busy} onClick={() => run(check)}>Test connection</button>}
        {connection?.credentialStored && !replacing && <button type="button" onClick={() => setReplacing(true)}>Replace key</button>}
        {connection && provider.id !== 'ollama' && !confirmRemove && <button type="button" onClick={() => setConfirmRemove(true)}>Remove</button>}
        {confirmRemove && <><span>Remove {provider.name} and its saved key?</span>
          <button type="button" className="danger" disabled={busy} onClick={remove}>Confirm remove</button>
          <button type="button" onClick={() => setConfirmRemove(false)}>Keep</button></>}
        <button type="button" onClick={() => dialog.current.close()}>Close</button>
      </div>
    </form>
  </dialog>;
}
