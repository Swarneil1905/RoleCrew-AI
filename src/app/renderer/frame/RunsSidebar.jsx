import React from 'react';
import { Icon } from '../../design/Icon.js';
import { ResizeHandle, Status } from './controls.jsx';

export function RunsSidebar({ layout, updateLayout, runs, visibleRuns, loading, error, refresh, query, setQuery, newRun, active, section, open }) {
  let content;
  if (loading) content = <p className="sidebar-note" role="status">Loading runs…</p>;
  else if (error) content = <div className="sidebar-note"><p className="error">Couldn’t load runs.</p><button onClick={refresh}>Retry</button></div>;
  else if (!visibleRuns.length) content = <p className="sidebar-note">{query ? 'No matching runs.' : 'No runs yet. Start with a goal.'}</p>;
  else content = visibleRuns.map(run => {
    const selected = section === 'runs' && run.runId === active;
    return <button className={selected ? 'run-row active' : 'run-row'} key={run.runId}
      aria-current={selected ? 'page' : undefined} onClick={() => open(run)}>
      <span className="run-row-title">{run.goal}</span><Status state={run.state} />
    </button>;
  });
  return <><aside className="sidebar" aria-label="Runs sidebar" data-focus-region style={{ width: layout.sidebarWidth }}>
    <div className="sidebar-title"><h2>RUNS</h2><button aria-label="Refresh runs" title="Refresh runs" onClick={refresh}>↻</button></div>
    <button className="new-run-button" onClick={newRun}>＋ New run</button>
    <label className="search-label"><span className="sr-only">Filter runs</span>
      <input type="search" placeholder="Filter runs…" value={query} onChange={event => setQuery(event.target.value)} /></label>
    <div className="sidebar-section"><span>YOUR RUNS</span><span>{runs.length}</span></div>
    <div className="run-list" aria-label="Recorded runs">{content}</div>
    <div className="sidebar-footer"><Icon name="connections" /><span>Local workspace<br /><small>Owned by you</small></span></div>
  </aside><ResizeHandle direction="vertical" value={layout.sidebarWidth} min={200} max={420} onChange={sidebarWidth => updateLayout({ sidebarWidth })} /></>;
}
