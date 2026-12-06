import React, { useState } from 'react';
import { AgentsView } from './AgentsView.jsx';
import { MissionControl } from './MissionControl.jsx';

// The Agents destination: what every live agent is doing now, and the library of agent files.
export function AgentsScreen({ client, runs, refresh, onNewRun, openRun }) {
  const [view, setView] = useState('live');
  return <div className="agents-screen">
    <div className="agents-switch" role="group" aria-label="Agents view">
      {[['live', 'Live'], ['library', 'Library']].map(([id, label]) =>
        <button key={id} type="button" aria-pressed={view === id} onClick={() => setView(id)}>{label}</button>)}</div>
    {view === 'live' ? <MissionControl runs={runs} client={client} refresh={refresh} onNewRun={onNewRun} openRun={openRun} />
      : <AgentsView client={client} />}
  </div>;
}
