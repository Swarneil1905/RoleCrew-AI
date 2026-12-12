import React, { useCallback, useEffect, useState } from 'react';
import { ProviderMark } from '../../design/ProviderMark.js';
import { Icon } from '../../design/Icon.js';
import { accountNote, cliRows } from './cli-agents-model.mjs';
import { checkLine } from './models-model.mjs';

const stateIcon = { ready: 'done', missing: 'failed', 'needs-sign-in': 'idle', unknown: 'idle' };

export function CliAgents({ client, connected }) {
  const [checks, setChecks] = useState(null);
  const [checkedAt, setCheckedAt] = useState(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [copied, setCopied] = useState('');
  const check = useCallback(async () => {
    setBusy(true);
    try { const result = await client.request('system.checks', {}); setChecks(result.checks); setCheckedAt(result.checkedAt); setError(''); }
    catch (reason) { setError(reason?.message || 'Could not reach the core.'); }
    finally { setBusy(false); }
  }, [client]);
  // The core keeps its last result, so the tab shows it at once while the live check runs.
  useEffect(() => {
    if (!connected) return;
    client.request('system.lastChecks', {}).then(last => {
      if (!last.checkedAt) return;
      setChecks(current => current ?? last.checks); setCheckedAt(current => current ?? last.checkedAt);
    }, () => {});
    check();
  }, [connected, check]);
  const copy = async command => {
    try { await navigator.clipboard.writeText(command); setCopied(command); }
    catch { setError('Could not copy. Select the command and copy it.'); }
  };
  return <section className="cli-agents" aria-label="CLI agents">
    <p className="muted">{accountNote}</p>
    <div className="cli-toolbar"><button onClick={check} disabled={busy}>Recheck</button>
      {checks && <span role="status" className="muted check-age">{checkLine(checkedAt, busy)}</span>}</div>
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
