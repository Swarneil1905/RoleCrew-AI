import React, { useCallback, useEffect, useState } from 'react';
import { ProviderMark } from '../../design/ProviderMark.js';
import { Icon } from '../../design/Icon.js';
import { accountNote, cliRows } from './cli-agents-model.mjs';

const stateIcon = { ready: 'done', missing: 'failed', 'needs-sign-in': 'idle', unknown: 'idle' };

export function CliAgents({ client, connected }) {
  const [checks, setChecks] = useState(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [copied, setCopied] = useState('');
  const check = useCallback(async () => {
    setBusy(true);
    try { setChecks((await client.request('system.checks', {})).checks); setError(''); }
    catch (reason) { setError(reason?.message || 'Could not reach the core.'); }
    finally { setBusy(false); }
  }, [client]);
  useEffect(() => { if (connected) check(); }, [connected, check]);
  const copy = async command => {
    try { await navigator.clipboard.writeText(command); setCopied(command); }
    catch { setError('Could not copy. Select the command and copy it.'); }
  };
  return <section className="cli-agents" aria-label="CLI agents">
    <p className="muted">{accountNote}</p>
    <div className="cli-toolbar"><button onClick={check} disabled={busy}>{busy ? 'Checking…' : 'Recheck'}</button></div>
    {error && <div role="alert" className="error">{error}</div>}
    {checks === null && !error && <p role="status" className="muted">Checking the CLIs on this computer…</p>}
    {checks && <ul className="cli-list">{cliRows(checks).map(row => <li key={row.id} data-cli={row.id} data-state={row.state}>
      <div className="cli-head"><ProviderMark provider={row.id} size={24} decorative /><strong>{row.name}</strong>
        <span className={'provider-status cli-' + row.state}><Icon name={stateIcon[row.state]} />{row.label}</span>
        {row.version && <span className="muted">{row.version}</span>}</div>
      {row.state === 'missing' && <p className="muted">{row.detail}. <a href={row.install} target="_blank" rel="noreferrer">Install guide</a></p>}
      {row.state === 'needs-sign-in' && <div className="cli-fix"><span>Run this in a terminal:</span>
        <code>{row.signIn}</code>
        <button onClick={() => copy(row.signIn)} aria-label={'Copy sign-in command for ' + row.name}>{copied === row.signIn ? 'Copied' : 'Copy'}</button>
        {row.signInNote && <span className="muted">{row.signInNote}</span>}</div>}
    </li>)}</ul>}
  </section>;
}
