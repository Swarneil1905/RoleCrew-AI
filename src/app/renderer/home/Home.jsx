import React, { useEffect, useState } from 'react';
import { Status } from '../frame/controls.jsx';
import { recentRuns, setupSummary, templateCard } from './home-model.mjs';
import { runTitle } from '../layouts/native-model.mjs';
import './home.css';

// Home (Native) and the top of Welcome (Workbench): what is ready, what ran lately, where to start.
export function Home({ client, connected, runs, openRun, onNewRun, openModels, embedded = false }) {
  const [checks, setChecks] = useState(null);
  const [crews, setCrews] = useState([]);
  const [error, setError] = useState('');
  useEffect(() => {
    if (!connected) return undefined;
    let live = true;
    client.request('system.checks', {}).then(result => { if (live) { setChecks(result.checks); setError(''); } },
      reason => { if (live) setError(reason?.message || 'The checks could not run.'); });
    client.request('crews.catalog', {}).then(result => Promise.all(result.crewIds.map(id =>
      client.request('crews.get', { crewId: id }).then(file => templateCard(id, file), () => templateCard(id, null)))))
      .then(cards => { if (live) setCrews(cards); }, () => {});
    return () => { live = false; };
  }, [client, connected]);
  const summary = setupSummary(checks);
  const recent = recentRuns(runs);
  return <div className="home" aria-label={embedded ? 'Welcome' : 'Home'}>
    <header>{embedded ? <h1 className="sr-only">RoleCrew AI</h1> : <h1>Home</h1>}
      <button className="primary" onClick={() => onNewRun()}>New run</button></header>
    <section aria-labelledby="home-setup"><h2 id="home-setup">Setup</h2>
      {error ? <p role="alert">Couldn’t run the setup checks. {error}</p> : <p role="status">{summary.headline}</p>}
      {summary.rows.length > 0 && <ul className="home-checks">{summary.rows.map(row => <li key={row.name} className={row.ready ? 'ready' : 'open'}>
        <strong>{row.name}</strong><span>{row.label}</span></li>)}</ul>}
      {summary.state === 'attention' && <button onClick={openModels}>Open Models</button>}
    </section>
    <section aria-labelledby="home-recent"><h2 id="home-recent">Recent runs</h2>
      {!recent.length ? <p>No runs yet. Choose New run to start one.</p>
        : <ul className="home-runs">{recent.map(run => <li key={run.runId}>
          <button onClick={() => openRun(run)}>{runTitle(run.goal)}</button><Status run={run} /></li>)}</ul>}
    </section>
    {!embedded && <section aria-labelledby="home-crews"><h2 id="home-crews">Crew templates</h2>
      {!crews.length ? <p>Saved crews appear here.</p> : <ul className="home-crews">{crews.map(crew => <li key={crew.id}>
        <button onClick={() => onNewRun(crew.id)}><strong>{crew.name}</strong><span>{crew.blurb}</span>
          {crew.agents > 0 && <span className="muted">{crew.agents === 1 ? '1 agent' : crew.agents + ' agents'}</span>}</button></li>)}</ul>}
    </section>}
  </div>;
}
