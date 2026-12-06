import React, { useState } from 'react';
import { inFlight, reconcileActions } from './composer-model.mjs';
import './composer.css';

// Shown when the core stopped while an agent may have been writing. The owner decides what happens to that step.
export function ReconcileBanner({ run, client, refresh, navigate }) {
  const [state, setState] = useState({ busy: '', error: '' });
  if (run.state !== 'needs_reconciliation') return null;
  async function decide(action) {
    setState({ busy: action, error: '' });
    try { await client.request('runs.reconcile', { runId: run.runId, action }); await refresh?.(); setState({ busy: '', error: '' }); }
    catch (reason) { setState({ busy: '', error: reason?.message || 'Could not apply that choice.' }); }
  }
  return <section className="reconcile" role="alert" aria-label="Interrupted step">
    <div className="reconcile-text"><strong>This run stopped mid-step.</strong>
      <span>{state.error || inFlight(run.agents || [])}</span></div>
    <button type="button" className="link" onClick={() => navigate?.({ type: 'selectTab', tab: 'diff' })}>Review changes</button>
    <div className="reconcile-actions">{reconcileActions.map(item =>
      <button key={item.action} type="button" className={item.action === 'resume' ? 'primary' : undefined} title={item.detail}
        disabled={!!state.busy} onClick={() => decide(item.action)}>{item.label}</button>)}</div>
  </section>;
}
