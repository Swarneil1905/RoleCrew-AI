import React, { useCallback, useEffect, useRef, useState } from 'react';
import { RpcClient } from '../protocol/generated/client.ts';
import { Icon } from '../design/Icon.js';
import { clampLayout, closeTab, readLayout, runState } from './workbench-state.js';
import { NewRun, RunPreview, RunControls, Connections } from './run-forms.jsx';
import { RunInspector } from './RunInspector.jsx';
import { OutputHost } from './AgentOutput.jsx';
import { CrewSetup } from './CrewSetup.jsx';
import { DiagnosticsSettings } from './DiagnosticsSettings.jsx';
import './workbench.css';
import './analyst.css';

const client = new RpcClient(window.rolecrew);
const layoutKey = 'rolecrew.workbench.layout.v1';
export function Status({ state }) {
  const { label, icon } = runState(state);
  return <span className={`run-state state-${icon}`}><Icon name={icon} />{label}</span>;
}
function AnalystRuns({ runs, active, open, loading, query, onFilter, error }) {
  return <section className="analyst-runs" aria-labelledby="analyst-runs-heading" data-focus-region>
    <header><h1 id="analyst-runs-heading">Runs</h1><input type="search" aria-label="Filter runs" placeholder="Filter runs…" value={query} onChange={event => onFilter(event.target.value)} /></header>
    <div className="analyst-table-scroll"><table aria-label="Recorded runs">
      <thead><tr><th scope="col">Goal</th><th scope="col">State</th><th scope="col">Crew</th><th scope="col">Events</th></tr></thead>
      <tbody>{runs.map(run => <tr key={run.runId} className={active === run.runId ? 'selected' : undefined}>
        <th scope="row"><button aria-current={active === run.runId ? 'true' : undefined} onClick={() => open(run)}>{run.goal}</button></th>
        <td><Status state={run.state} /></td><td>{run.crewId}</td><td>{run.lastSeq}</td>
      </tr>)}</tbody>
    </table></div>
    {!runs.length && <p role="status">{loading ? 'Loading runs…' : error ? 'Run history unavailable.' : query ? 'No matching runs.' : 'No runs yet. Choose New run to start.'}</p>}
  </section>;
}
function RunNotice({ state }) {
  if (state === 'awaiting_approval') return <div className="analyst-message" role="status"><Icon name="waiting" />Waiting for you. Review the request in the thread.</div>;
  if (state === 'failed' || state === 'needs_reconciliation') return <div className="analyst-message" role="alert"><Icon name="failed" />{state === 'failed' ? 'This run failed.' : 'This run needs reconciliation.'} Review its recorded events.</div>;
  return null;
}
function Tabs({ items, active, onSelect, onClose, label }) {
  function move(event) {
    if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return;
    event.preventDefault();
    const tabs = [...event.currentTarget.querySelectorAll('[role=tab]')];
    const index = tabs.indexOf(document.activeElement);
    const next = event.key === 'Home' ? 0 : event.key === 'End' ? tabs.length - 1
      : (index + (event.key === 'ArrowRight' ? 1 : -1) + tabs.length) % tabs.length;
    tabs[next]?.focus();
  }
  return <div className="tabs" role="tablist" aria-label={label} onKeyDown={move}>
    {items.map(item => <div className={`tab-wrap ${item.id === active ? 'selected' : ''}`} key={item.id}>
      <button role="tab" id={`${label}-${item.id}`} aria-controls={`${label}-body`} aria-selected={item.id === active}
        tabIndex={item.id === active ? 0 : -1} onClick={() => onSelect(item.id)}
        onAuxClick={event => { if (event.button === 1 && item.closable) { event.preventDefault(); onClose(item.id); } }}>
        {item.icon && <Icon name={item.icon} />}<span>{item.label}</span></button>
      {item.closable && <button className="tab-close" aria-label={`Close ${item.label}`} onClick={() => onClose(item.id)}>×</button>}
    </div>)}
  </div>;
}
function ResizeHandle({ direction, value, min, max, onChange }) {
  const drag = useRef(null);
  return <div className={`resize-handle ${direction}`} role="separator" tabIndex={0}
    aria-label={direction === 'vertical' ? 'Resize sidebar' : 'Resize bottom panel'}
    aria-orientation={direction} aria-valuemin={min} aria-valuemax={Math.round(max)} aria-valuenow={Math.round(value)}
    onKeyDown={event => {
      const positive = direction === 'vertical' ? 'ArrowRight' : 'ArrowUp';
      const negative = direction === 'vertical' ? 'ArrowLeft' : 'ArrowDown';
      if (![positive, negative, 'Home', 'End'].includes(event.key)) return;
      event.preventDefault();
      onChange(event.key === 'Home' ? min : event.key === 'End' ? max : Math.max(min, Math.min(max, value + (event.key === positive ? 16 : -16))));
    }}
    onPointerDown={event => { event.currentTarget.setPointerCapture(event.pointerId); drag.current = { x: event.clientX, y: event.clientY, value }; }}
    onPointerMove={event => { if (drag.current) onChange(Math.max(min, Math.min(max, drag.current.value +
      (direction === 'vertical' ? event.clientX - drag.current.x : drag.current.y - event.clientY)))); }}
    onPointerUp={() => { drag.current = null; }} onLostPointerCapture={() => { drag.current = null; }} />;
}
export function Workbench({ renderThread, renderRunControls }) {
  const [layout, setLayout] = useState(() => { try { return clampLayout(readLayout(localStorage.getItem(layoutKey)), innerHeight); } catch { return clampLayout({}, innerHeight); } });
  const [runs, setRuns] = useState([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [connected, setConnected] = useState(false);
  const [tabs, setTabs] = useState({ tabs: ['welcome'], active: 'welcome' });
  const [section, setSection] = useState('runs');
  const [creating, setCreating] = useState(false);
  const [crewOpened, setCrewOpened] = useState(false);
  const [outputHost, setOutputHost] = useState(null);
  const [panel, setPanel] = useState('Trace');
  const [query, setQuery] = useState('');
  const [height, setHeight] = useState(innerHeight);
  const refreshId = useRef(0);
  const refresh = useCallback(async () => {
    const id = ++refreshId.current;
    try {
      const result = await client.request('runs.list', {});
      if (id !== refreshId.current) return;
      setRuns(result.runs); setConnected(true); setError('');
    } catch (error) { if (id === refreshId.current) { setError(error?.message || 'Could not reach the core.'); setConnected(false); } }
    finally { if (id === refreshId.current) setLoading(false); }
  }, []);
  useEffect(() => {
    let stopped = false; let timer;
    async function poll() { await refresh(); if (!stopped) timer = setTimeout(poll, 2500); }
    poll(); return () => { stopped = true; ++refreshId.current; clearTimeout(timer); };
  }, [refresh]);
  useEffect(() => {
    document.documentElement.dataset.theme = layout.theme;
    try { localStorage.setItem(layoutKey, JSON.stringify(layout)); } catch { /* Layout remains usable when profile storage is unavailable. */ }
  }, [layout]);
  useEffect(() => {
    function resize() { setHeight(innerHeight); setLayout(previous => clampLayout(previous, innerHeight)); }
    window.addEventListener('resize', resize); return () => window.removeEventListener('resize', resize);
  }, []);
  const updateLayout = patch => setLayout(previous => ({ ...previous, ...patch }));
  function close(id) {
    setTabs(previous => closeTab(previous.tabs, previous.active, id));
    requestAnimationFrame(() => {
      const next = document.querySelector('.editor-tabs [aria-selected=true], .analyst-runs [aria-current=true]')
        || document.querySelector('.analyst-runs input');
      next?.focus();
    });
  }
  function open(run) {
    setSection('runs');
    setCreating(false);
    setTabs(previous => ({ tabs: previous.tabs.includes(run.runId) ? previous.tabs : [...previous.tabs, run.runId], active: run.runId }));
  }
  function newRun() {
    setSection('runs');
    setCreating(true);
    setTabs(previous => ({ ...previous, active: 'welcome' }));
  }
  useEffect(() => {
    function keyboard(event) {
      if (event.key === 'F6') {
        event.preventDefault();
        const regions = [...document.querySelectorAll('[data-focus-region]')];
        const index = regions.findIndex(region => region.contains(document.activeElement));
        const next = regions[(index + (event.shiftKey ? -1 : 1) + regions.length) % regions.length];
        (next?.querySelector('button:not(:disabled), [tabindex="0"], input, textarea') || next)?.focus();
        return;
      }
      if (event.target.closest('input, textarea, select, [contenteditable=true]')) return;
      if (!event.ctrlKey || event.altKey) return;
      const key = event.key.toLowerCase();
      if (key === 'b') { event.preventDefault(); setLayout(previous => ({ ...previous, sidebarOpen: !previous.sidebarOpen })); }
      if (key === 'j') { event.preventDefault(); setLayout(previous => ({ ...previous, panelOpen: !previous.panelOpen })); }
      if (key === 'w' && section === 'runs') { event.preventDefault(); close(tabs.active); }
    }
    window.addEventListener('keydown', keyboard); return () => window.removeEventListener('keydown', keyboard);
  }, [tabs.active, section]);
  const analyst = layout.theme === 'light';
  const run = runs.find(item => item.runId === tabs.active);
  const visibleRuns = runs.filter(item => `${item.goal} ${item.runId}`.toLowerCase().includes(query.toLowerCase()));
  const editorItems = tabs.tabs.map(id => ({ id, label: id === 'welcome' ? 'Welcome' : runs.find(run => run.runId === id)?.goal || id, icon: id === 'welcome' ? 'crews' : 'runs', closable: id !== 'welcome' }));
  return <div className={analyst ? 'workbench analyst' : 'workbench'}>
    <header className="titlebar"><img className="brand-mark" src="../brand/rolecrew.png" alt="" /><strong>RoleCrew AI</strong><span className="title-divider">/</span><span className="muted">{analyst ? 'Native light' : 'Workbench'}</span><div className="title-actions"><button onClick={() => updateLayout({ sidebarOpen: !layout.sidebarOpen })} aria-expanded={layout.sidebarOpen} aria-label={analyst ? 'Toggle navigation labels' : 'Toggle sidebar'} title="Toggle sidebar (Ctrl+B)">{analyst ? 'Navigation' : 'Sidebar'}</button><button onClick={() => updateLayout({ panelOpen: !layout.panelOpen })} aria-expanded={layout.panelOpen} title="Toggle bottom panel (Ctrl+J)">Panel</button></div></header>
    <div className="workspace-grid">
      <nav className={analyst && layout.sidebarOpen ? 'activity-bar expanded' : 'activity-bar'} aria-label={analyst ? 'Navigation pane' : 'Activity bar'} data-focus-region>
        {[['runs', 'Runs'], ['crews', 'Crews'], ['connections', 'Connections'], ['settings', 'Settings']].map(([id, name]) => <button key={id} aria-label={name} aria-pressed={section === id} title={name} onClick={() => { setSection(id); if (id === 'crews') setCrewOpened(true); }}><Icon name={id} size={20} />{analyst && layout.sidebarOpen && <span>{name}</span>}</button>)}
        <span className="activity-spacer" /><span className="local-indicator" title="Local desktop">RC</span>
      </nav>
      {!analyst && layout.sidebarOpen && <><aside className="sidebar" aria-label="Runs sidebar" data-focus-region style={{ width: layout.sidebarWidth }}>
        <div className="sidebar-title"><h2>RUNS</h2><button aria-label="Refresh runs" title="Refresh runs" onClick={refresh}>↻</button></div>
        <button className="new-run-button" onClick={newRun}>＋ New run</button>
        <label className="search-label"><span className="sr-only">Filter runs</span><input type="search" placeholder="Filter runs…" value={query} onChange={event => setQuery(event.target.value)} /></label>
        <div className="sidebar-section"><span>YOUR RUNS</span><span>{runs.length}</span></div>
        <div className="run-list" aria-label="Recorded runs">
          {loading ? <p className="sidebar-note" role="status">Loading runs…</p> : error ? <div className="sidebar-note"><p className="error">Couldn’t load runs.</p><button onClick={refresh}>Retry</button></div> : !visibleRuns.length ? <p className="sidebar-note">{query ? 'No matching runs.' : 'No runs yet. Start with a goal.'}</p> : visibleRuns.map(item => <button className={`run-row ${item.runId === tabs.active && section === 'runs' ? 'active' : ''}`} key={item.runId} aria-current={item.runId === tabs.active && section === 'runs' ? 'page' : undefined} onClick={() => open(item)}><span className="run-row-title">{item.goal}</span><Status state={item.state} /></button>)}
        </div><div className="sidebar-footer"><Icon name="connections" /><span>Local workspace<br /><small>Owned by you</small></span></div>
      </aside><ResizeHandle direction="vertical" value={layout.sidebarWidth} min={200} max={420} onChange={sidebarWidth => updateLayout({ sidebarWidth })} /></>}
      <div className="editor-column">
        {!analyst && <div className="editor-tabs" data-focus-region><Tabs label="Editor" items={section === 'runs' ? editorItems : [{ id: section, label: { settings: 'Settings', connections: 'Connections', crews: 'Crew setup' }[section], icon: section }]} active={section === 'runs' ? tabs.active : section} onSelect={active => { if (section === 'runs') setTabs(previous => ({ ...previous, active })); }} onClose={close} /></div>}
        <div className="run-toolbar" aria-label={analyst ? 'Command bar' : 'Run controls'} role="region" data-focus-region={analyst || undefined}>
          {analyst && <><button className="primary" onClick={newRun}>New run</button><button aria-label="Refresh runs" onClick={refresh}>Refresh</button></>}
          <span className="run-toolbar-context">{run ? <><span className="run-toolbar-goal" title={run.goal}>{run.goal}</span><Status state={run.state} /></> : 'Select a run to control it'}</span>
          <div key={run?.runId || 'no-run'}>{run && renderRunControls ? renderRunControls({ run, client, refresh }) : <RunControls run={run} client={client} refresh={refresh} />}</div>
        </div>
        {analyst && error && <div className="analyst-message" role="alert"><Icon name="failed" /><span>Couldn’t refresh runs. {error}</span><button onClick={refresh}>Retry</button></div>}
        <OutputHost.Provider value={outputHost}><main className={analyst && section === 'runs' ? 'editor-main analyst-split' : 'editor-main'} data-focus-region={analyst ? undefined : true} tabIndex={-1}>
          {analyst && section === 'runs' && <AnalystRuns runs={visibleRuns} active={tabs.active} open={open} loading={loading} query={query} onFilter={setQuery} error={error} />}
          <section id="Editor-body" role={analyst ? 'region' : 'tabpanel'} aria-label={analyst ? (section === 'runs' ? 'Run detail' : section) : undefined}
            aria-labelledby={analyst ? undefined : `Editor-${section === 'runs' ? tabs.active : section}`} data-focus-region={analyst || undefined} tabIndex={analyst ? -1 : undefined}>
            {section === 'crews' ? null : section === 'settings' ? <div className="detail-content"><div className="eyebrow">PREFERENCES</div><h1>Settings</h1><label>Appearance<select value={layout.theme} onChange={event => updateLayout({ theme: event.target.value })}><option value="system">Follow system</option><option value="dark">Workbench dark</option><option value="light">Native light</option></select></label><p className="muted">Appearance and panel sizes are saved in this desktop profile.</p><button onClick={() => setLayout(clampLayout({}, height))}>Reset layout</button><DiagnosticsSettings/></div>
              : section === 'connections' ? <Connections client={client} /> : analyst && tabs.active === 'welcome' && !creating ? <div className="detail-content"><h2>Run detail</h2><p>Select a run to see its thread and ledger.</p></div>
              : tabs.active === 'welcome' ? <NewRun client={client} connected={connected} onCreated={created => { setRuns(previous => [...previous.filter(item => item.runId !== created.runId), created]); open(created); refresh(); }} />
              : run ? <div className="run-detail"><div className="run-heading"><div><div className="eyebrow">RUN · {run.runId}</div><h1>{run.goal}</h1><Status state={run.state} /></div></div>
                {analyst && <RunNotice state={run.state} />}
                {!renderThread && <RunPreview key={run.runId} run={run} client={client} refresh={refresh} />}
                {renderThread ? renderThread({ run, client, refresh }) : <div className="detail-content"><h2>Run details</h2><dl><dt>Crew</dt><dd>{run.crewId}</dd><dt>Recorded events</dt><dd>{run.lastSeq}</dd></dl></div>}</div>
              : <div className="detail-content"><h1>Run unavailable</h1><p>Refresh the run list to try again.</p><button onClick={refresh}>Refresh runs</button></div>}
            {crewOpened && <div hidden={section !== 'crews'}><CrewSetup client={client} connected={connected} /></div>}
          </section>
        </main></OutputHost.Provider>
        {layout.panelOpen && <><ResizeHandle direction="horizontal" value={layout.panelHeight} min={120} max={Math.max(120, height / 2)} onChange={panelHeight => updateLayout({ panelHeight })} />
          <section className="bottom-panel" aria-label="Bottom panel" data-focus-region style={{ height: layout.panelHeight }}>
            <div className="panel-header"><Tabs label="Panel" items={['Trace', 'Checks', 'Events', 'Output'].map(id => ({ id, label: id }))} active={panel} onSelect={setPanel} /><button aria-label="Collapse bottom panel" onClick={() => { updateLayout({ panelOpen: false }); document.querySelector('.title-actions button:last-child')?.focus(); }}>×</button></div>
            <div id="Panel-body" role="tabpanel" aria-labelledby={`Panel-${panel}`} className="panel-body">
              {panel === 'Output' ? <div ref={setOutputHost}>{!run || section !== 'runs' ? <p>Open a run to see its command output.</p> : null}</div> : panel === 'Checks' ? <><span className={connected ? 'state-done' : 'state-waiting'}><Icon name={connected ? 'done' : 'waiting'} /> {connected ? 'Core connected' : loading ? 'Connecting to core…' : 'Core needs attention'}</span><p className="muted">{connected ? 'Run history is available from the local core.' : error || 'Waiting for the local core.'}</p>{!connected && <button onClick={refresh}>Retry connection</button>}</>
                : panel === 'Events' ? <><p>{run ? `${run.lastSeq} recorded events for this run.` : 'Select a run to inspect its recorded activity.'}</p><p className="muted">Messages and approvals appear in the run Thread.</p></>
                : run && section === 'runs' ? <RunInspector key={run.runId} run={run} client={client} /> : <p>Select a run to inspect its trace.</p>}
            </div>
          </section></>}
      </div>
    </div>
    <footer className="status-bar" aria-label="Status bar" data-focus-region>
      <button onClick={newRun}><Icon name="crews" /> Local workspace</button>
      {run && <button onClick={() => setSection('runs')}><Status state={run.state} /></button>}
      <span className="status-spacer" /><button onClick={() => { setPanel('Checks'); updateLayout({ panelOpen: true }); }}><Icon name={connected ? 'done' : 'waiting'} />{connected ? 'Core connected' : loading ? 'Connecting…' : 'Core · Needs attention'}</button><button onClick={() => setSection('connections')}><Icon name="connections" /> Connections</button>
    </footer>
  </div>;
}

