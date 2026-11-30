import React, { useEffect, useRef, useState } from 'react';
import { Icon } from '../../design/Icon.js';
import { ResizeHandle } from './controls.jsx';
import { runState } from '../workbench-state.js';
import { agentState, groupRuns, runMenuItems, runMeta } from '../sidebar-model.mjs';
import '../sidebar.css';

// Right-click, Shift+F10 or the Menu key on a run row. Escape or an action returns focus to the row.
function RunMenu({ menu, close, onAction }) {
  const list = useRef(null);
  useEffect(() => {
    list.current?.querySelector('button:not(:disabled)')?.focus();
    const outside = event => { if (!list.current?.contains(event.target)) close(false); };
    window.addEventListener('pointerdown', outside);
    return () => window.removeEventListener('pointerdown', outside);
  }, []);
  function keyDown(event) {
    const items = [...list.current.querySelectorAll('button:not(:disabled)')];
    const at = items.indexOf(document.activeElement);
    const next = { ArrowDown: at + 1, ArrowUp: at - 1, Home: 0, End: items.length - 1 }[event.key];
    if (next != null) { event.preventDefault(); items[(next + items.length) % items.length]?.focus(); }
    if (event.key === 'Escape' || event.key === 'Tab') { event.preventDefault(); close(true); }
  }
  return <ul role="menu" aria-label={'Actions for ' + menu.run.goal.split('\n')[0]} className="run-menu menu-popup" ref={list}
    style={{ left: menu.x, top: menu.y }} onKeyDown={keyDown}>
    {runMenuItems(menu.run).map(item => <li role="none" key={item.id}>
      <button role="menuitem" tabIndex={-1} disabled={item.disabled} onClick={() => { close(true); onAction(menu.run, item.id); }}>{item.label}</button>
    </li>)}
  </ul>;
}

function RunRow({ run, selected, open, openMenu }) {
  const { label, icon } = runState(run.state);
  const meta = runMeta(run);
  return <button className={selected ? 'run-row active' : 'run-row'} aria-current={selected ? 'page' : undefined} data-run-id={run.runId}
    aria-haspopup="menu" aria-keyshortcuts="Shift+F10" onClick={() => open(run)}
    onContextMenu={event => { event.preventDefault(); openMenu(run, event.currentTarget, event.clientX, event.clientY); }}
    onKeyDown={event => {
      if ((event.key === 'F10' && event.shiftKey) || event.key === 'ContextMenu') { event.preventDefault(); openMenu(run, event.currentTarget); }
    }}>
    <span className={'run-row-state state-' + icon}><Icon name={icon} /></span>
    <span className="run-row-title">{run.goal.split('\n')[0]}</span><span className="sr-only">, {label}</span>
    {meta && <span className="run-row-meta"><span className="sr-only">, </span>{meta}</span>}
  </button>;
}

function Crew({ run, target }) {
  const list = useRef(null);
  const current = run && target?.runId === run.runId ? target.agentId : null;
  // Focus the participant chosen from the palette once its row renders and the palette has closed.
  useEffect(() => {
    if (current && !document.querySelector('dialog[open]'))
      list.current?.querySelector(`[data-agent-id="${CSS.escape(current)}"]`)?.focus();
  }, [current, target, run?.agents?.length]);
  if (!run) return null;
  const name = run.crewName || run.crewId;
  return <section className="sidebar-crew" aria-label={'Crew · ' + name}>
    <h2 className="sidebar-section"><span>Crew · {name}</span><span>{run.agents?.length || 0}</span></h2>
    {!run.agents?.length ? <p className="sidebar-note">No agents recorded yet.</p> : <ul ref={list}>{run.agents.map(agent => {
      const state = agentState(agent.state);
      return <li key={agent.agentId} className="crew-row" data-agent-id={agent.agentId} tabIndex={-1}
        aria-current={current === agent.agentId || undefined}>
        <span className="provider-mark" aria-hidden="true">{(agent.runtime || '?').slice(0, 2).toUpperCase()}</span>
        <span className="crew-name"><strong>{agent.name}</strong><small>{agent.runtime === 'unknown' ? 'Runtime not recorded' : agent.runtime}</small></span>
        <span className="crew-badges"><span className="kind-badge">{agent.kind}</span>{agent.writes && <span className="kind-badge writer">Writer</span>}</span>
        <span className={'crew-state state-' + state.icon}><Icon name={state.icon} />{state.label}</span>
      </li>;
    })}</ul>}
  </section>;
}

export function RunsSidebar({ layout, updateLayout, runs, visibleRuns, loading, error, refresh, query, setQuery, newRun, active, section, open,
  runAction, notice, agentTarget }) {
  const [menu, setMenu] = useState(null);
  function openMenu(run, row, x, y) {
    const bounds = row.getBoundingClientRect();
    setMenu({ run, row, x: x ?? bounds.left + 16, y: y ?? bounds.bottom });
  }
  function closeMenu(restore) {
    const row = menu?.row;
    setMenu(null);
    if (restore) (row?.isConnected ? row : document.querySelector(`[data-run-id="${CSS.escape(menu.run.runId)}"]`))?.focus();
  }
  const groups = groupRuns(visibleRuns);
  let content;
  if (loading && !runs.length) content = <p className="sidebar-note" role="status">Loading runs…</p>;
  else if (error && !runs.length) content = <div className="sidebar-note" role="alert">
    <p className="error">Couldn’t load runs. The local core is not responding.</p>
    <button onClick={refresh}>Retry</button></div>;
  else if (!runs.length) content = <div className="sidebar-note"><p>No runs yet. Start one from a crew template.</p>
    <button onClick={newRun}>New run</button></div>;
  else if (!groups.length) content = <p className="sidebar-note">No matching runs.</p>;
  else content = groups.map(group => <section key={group.name} className="run-group" aria-labelledby={'run-group-' + group.name}>
    <h3 className="sidebar-section" id={'run-group-' + group.name}>
      <span>{group.name}</span><span aria-label={group.runs.length + ' runs'}>{group.runs.length}</span></h3>
    {group.runs.map(run => <RunRow key={run.runId} run={run} selected={section === 'runs' && run.runId === active} open={open} openMenu={openMenu} />)}
  </section>);
  const activeRun = runs.find(run => run.runId === active);
  return <><aside className="sidebar" aria-label="Runs sidebar" data-focus-region style={{ width: layout.sidebarWidth }}>
    <div className="sidebar-title"><h2>RUNS</h2><button aria-label="Refresh runs" title="Refresh runs" onClick={refresh}>↻</button></div>
    <button className="new-run-button" onClick={newRun} aria-keyshortcuts="Control+N">＋ New run</button>
    <label className="search-label"><span className="sr-only">Filter runs</span>
      <input type="search" placeholder="Filter runs…" value={query} onChange={event => setQuery(event.target.value)} /></label>
    {error && runs.length > 0 && <p className="sidebar-note error" role="alert">Couldn’t refresh runs. Showing the last known list.</p>}
    <div className="run-list" aria-label="Recorded runs">{content}</div>
    <span className="sr-only" role="status">{notice}</span>
    {notice && <p className="sidebar-note sidebar-notice" aria-hidden="true">{notice}</p>}
    <Crew run={activeRun} target={agentTarget} />
    {menu && <RunMenu menu={menu} close={closeMenu} onAction={runAction} />}
  </aside><ResizeHandle direction="vertical" value={layout.sidebarWidth} min={200} max={420} onChange={sidebarWidth => updateLayout({ sidebarWidth })} /></>;
}
