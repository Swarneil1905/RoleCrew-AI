import React, {useEffect, useState} from 'react';

export function DiagnosticsSettings() {
  const [consent,setConsent] = useState(null);
  const [busy,setBusy] = useState(false);
  const [message,setMessage] = useState('');
  useEffect(() => {
    let mounted = true;
    window.rolecrewDiagnostics.read().then(result => { if (mounted) setConsent(result); },
      () => { if (mounted) setMessage('Could not read diagnostic preferences.'); });
    return () => { mounted = false; };
  },[]);
  async function change(action, confirmation) {
    setBusy(true);
    setMessage('');
    try {
      setConsent(await action());
      setMessage(confirmation);
    } catch { setMessage('Could not complete this action. Please try again.'); }
    finally { setBusy(false); }
  }
  return <section className="diagnostics-settings" aria-labelledby="diagnostics-heading">
    <h2 id="diagnostics-heading">Diagnostics</h2>
    <label><input type="checkbox" checked={consent?.enabled === true} disabled={!consent || busy}
      onChange={event => { const enabled = event.target.checked;
        change(() => window.rolecrewDiagnostics.setEnabled(enabled), enabled ? '' : 'Local report deleted.'); }}/>
      Collect a local reliability report</label>
    <p className="muted">Off by default. Counts app sessions, unexpected shutdowns, renderer failures and core reconnects.
      The report stays on this device until you share it. Turning this off deletes the local counts.</p>
    {consent?.enabled && <>
      <h3>Report preview</h3><pre aria-label="Diagnostic report">{JSON.stringify(consent.report,null,2)}</pre>
      <p className="muted">To share, copy the report and paste it into a GitHub issue. People with access to the repository can read the issue.</p>
      <button disabled={busy} onClick={() => change(() => window.rolecrewDiagnostics.copy(), 'Report copied.')}>Copy report</button>{' '}
      <button disabled={busy} onClick={() => change(() => window.rolecrewDiagnostics.openFeedback(), '')}>Open GitHub feedback</button>
    </>}
    {message && <p role="status">{message}</p>}
  </section>;
}
