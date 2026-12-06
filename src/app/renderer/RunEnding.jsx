import React, { useState } from 'react';
import { ending, rerunSeed } from './run-end-model.mjs';
import './run-ending.css';

const words = { accept: 'Accept result', again: 'Run again', raise: 'Run again with more rounds' };
const label = (name, run) => name === 'raise' && run.endReason === 'budget' ? 'Run again with a larger budget' : words[name];

// What happened and the next step for a finished run. Accepting is the only way a run becomes Done.
export function RunEnding({ run, client, refresh, onNewRun }) {
  const [error, setError] = useState('');
  const end = ending(run);
  if (!end) return null;
  async function accept() {
    setError('');
    try { await client.request('runs.accept', { runId: run.runId }); await refresh(); }
    catch (reason) { setError(reason?.message || 'The result could not be accepted.'); }
  }
  const act = { accept, again: () => onNewRun(rerunSeed(run, false)), raise: () => onNewRun(rerunSeed(run, true)) };
  return <div className="run-ending" role="status" aria-label="How this run ended">
    <p>{end.text}</p>
    {end.actions.map(name => <button key={name} className={name === 'accept' ? 'primary' : undefined} onClick={act[name]}>{label(name, run)}</button>)}
    {error && <p role="alert" className="error">{error}</p>}
  </div>;
}
