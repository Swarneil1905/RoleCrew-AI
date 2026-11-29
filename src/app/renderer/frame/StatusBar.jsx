import React from 'react';
import { Icon } from '../../design/Icon.js';
import { Status } from './controls.jsx';

export function StatusBar({ run, newRun, setSection, openChecks, connected, loading }) {
  return <footer className="status-bar" aria-label="Status bar" data-focus-region>
    <button onClick={newRun}><Icon name="crews" /> Local workspace</button>
    {run && <button onClick={() => setSection('runs')}><Status state={run.state} /></button>}
    <span className="status-spacer" />
    <button onClick={openChecks}><Icon name={connected ? 'done' : 'waiting'} />
      {connected ? 'Core connected' : loading ? 'Connecting…' : 'Core · Needs attention'}</button>
    <button onClick={() => setSection('connections')}><Icon name="connections" /> Connections</button>
  </footer>;
}
