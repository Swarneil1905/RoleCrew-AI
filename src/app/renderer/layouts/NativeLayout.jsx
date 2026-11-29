import React from 'react';
import { Status } from '../frame/controls.jsx';

function AnalystRuns({ runs, active, open, loading, query, onFilter, error }) {
  return <section className="analyst-runs" aria-labelledby="analyst-runs-heading" data-focus-region>
    <header><h1 id="analyst-runs-heading">Runs</h1>
      <input type="search" aria-label="Filter runs" placeholder="Filter runs…" value={query} onChange={event => onFilter(event.target.value)} /></header>
    <div className="analyst-table-scroll"><table aria-label="Recorded runs">
      <thead><tr><th scope="col">Goal</th><th scope="col">State</th><th scope="col">Crew</th><th scope="col">Events</th></tr></thead>
      <tbody>{runs.map(run => <tr key={run.runId} className={active === run.runId ? 'selected' : undefined}>
        <th scope="row"><button aria-current={active === run.runId ? 'true' : undefined} onClick={() => open(run)}>{run.goal}</button></th>
        <td><Status state={run.state} /></td><td>{run.crewId}</td><td>{run.lastSeq}</td>
      </tr>)}</tbody>
    </table></div>
    {!runs.length && <p
      role="status">{loading ? 'Loading runs…' : error ? 'Run history unavailable.'
        : query ? 'No matching runs.' : 'No runs yet. Choose New run to start.'}</p>}
  </section>;
}

export function nativeLayout({ newRun, refresh, visibleRuns, active, open, loading, query, setQuery, error, section }) {
  return {
    native: true,
    commands: <>
      <button className="primary" onClick={newRun}>New run</button>
      <button aria-label="Refresh runs" onClick={refresh}>Refresh</button>
    </>,
    runList: section === 'runs' && <AnalystRuns runs={visibleRuns} active={active} open={open}
      loading={loading} query={query} onFilter={setQuery} error={error} />
  };
}
