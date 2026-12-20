import React, { useEffect, useRef, useState } from 'react';
import { Icon } from '../../design/Icon.js';
import { ResizeHandle } from './controls.jsx';
import { runStateOf } from '../run-end-model.mjs';
import { runTitle } from '../layouts/native-model.mjs';
import { agentStateIn, groupId, groupRuns, runMenuItems, runMeta, waitingNote } from '../sidebar-model.mjs';
import { agentDisplay, crewDisplay } from '../names.mjs';
import { Button, CheckMark, SearchField, Spinner } from '../../design/components.jsx';
import '../sidebar.css';
import { useNow } from '../use-now.js';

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
  return <ul role="menu" aria-label={'Actions for ' + runTitle(menu.run.goal)} className="run-menu menu-popup" ref={list}
    style={{ left: menu.x, top: menu.y }} onKeyDown={keyDown}>
    {runMenuItems(menu.run).map(item => <li role="none" key={item.id}>
      <button role="menuitem" tabIndex={-1} disabled={item.disabled} onClick={() => { close(true); onAction(menu.run, item.id); }}>{item.label}</button>
    </li>)}
  </ul>;
}

// v0.3 runs list (RD-05): a card for runs that need you, a dot and spinner for running ones, and a mark and age for the rest.
function RunRow({ run, group, selected, open, openMenu, now }) {
  const { label, icon, text } = runStateOf(run);
  const meta = runMeta(run, new Date(now));
  const props = { 'aria-current': selected ? 'page' : undefined, 'data-run-id': run.runId, 'aria-haspopup': 'menu', 'aria-keyshortcuts': 'Shift+F10',
    title: text || undefined, onClick: () => open(run),
    onContextMenu: event => { event.preventDefault(); openMenu(run, event.currentTarget, event.clientX, event.clientY); },
    onKeyDown: event => {
      if ((event.key === 'F10' && event.shiftKey) || event.key === 'ContextMenu') { event.preventDefault(); openMenu(run, event.currentTarget); }
    } };
  const title = <><span className="run-row-title">{runTitle(run.goal)}</span><span className="sr-only">, {label}</span></>;
  const age = meta && <span className="run-row-meta"><span className="sr-only">, </span>{meta}</span>;
  if (group === 'Needs you') return <button className="run-row run-card" {...props}>
    <span className="run-card-line"><span className="run-dot" data-tone="waiting" />{title}{age}</span>
    <span className="run-card-note">{waitingNote(run)}</span>
  </button>;
  if (group === 'Running') return run.state === 'paused'
    ? <button className="run-row" {...props}><span className="run-dot" data-tone="paused" />{title}<span className="run-row-meta">Paused</span></button>
    : <button className="run-row" {...props}><span className="run-dot" data-tone="running" />{title}<Spinner /></button>;
  return <button className="run-row" {...props}>
    {icon === 'done' ? <span className="run-mark" data-tone="done"><CheckMark /></span>
      : <span className={'run-mark state-' + icon}><Icon name={icon} size={16} /></span>}{title}{age}</button>;
}

// Until the crew graph (RD-05, last part) shows each agent's state, the list keeps the crew under it.
function Crew({ run, target }) {
  // The run's participant card takes focus; the sidebar marks the same agent as current.
  const current = run && target?.runId === run.runId ? target.agentId : null;
  if (!run) return null;
  const name = crewDisplay(run);
  return <section className="sidebar-crew" aria-label={'Crew · ' + name}>
    <h2><span>Crew · {name}</span><span>{run.agents?.length || 0}</span></h2>
    {!run.agents?.length ? <p className="sidebar-note">No agents recorded yet.</p> : <ul>{run.agents.map(agent => {
      const state = agentStateIn(agent, run);
      return <li key={agent.agentId} className="crew-row" data-agent-id={agent.agentId} tabIndex={-1}
        aria-current={current === agent.agentId || undefined}>
        <span className="provider-mark" aria-hidden="true">{(agent.runtime || '?').slice(0, 2).toUpperCase()}</span>
        <span className="crew-name"><strong>{agentDisplay(agent, run)}</strong><small>{agent.model || 'Model unknown'}</small>
          <span className="sr-only">, {agent.runtime === 'unknown' ? 'runtime unknown' : agent.runtime}</span></span>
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
  useEffect(() => {
    const listener = event => { if (event.detail?.id === 'runs.refresh') refresh(); };
    window.addEventListener('rolecrew:command', listener);
    return () => window.removeEventListener('rolecrew:command', listener);
  }, [refresh]);
  // Ages are whole minutes, so a 15-second refresh keeps them current without re-rendering every second (QA-07).
  const now = useNow(15000);
  const groups = groupRuns(visibleRuns);
  let content;
  if (loading && !runs.length) content = <p className="sidebar-note" role="status">Loading runs…</p>;
  else if (error && !runs.length) content = <div className="sidebar-note" role="alert">
    <p className="error">Couldn’t load runs. The local core is not responding.</p>
    <button onClick={refresh}>Retry</button></div>;
  else if (!runs.length) content = <p className="sidebar-note">No runs yet. Start one with New run.</p>;
  else if (!groups.length) content = <p className="sidebar-note">No matching runs.</p>;
  else content = groups.map(group => <section key={group.name} className="run-group" data-group={group.name} aria-labelledby={groupId(group.name)}>
    <h3 className="rc-label" id={groupId(group.name)}>{group.name}
      <span className="sr-only">, {group.runs.length} {group.runs.length === 1 ? 'run' : 'runs'}</span></h3>
    {group.runs.map(run => <RunRow key={run.runId} run={run} group={group.name} selected={section === 'runs' && run.runId === active} open={open}
      openMenu={openMenu} now={now} />)}
  </section>);
  return <><aside className="rc sidebar runs-list" aria-label="Runs sidebar" data-focus-region style={{ width: layout.sidebarWidth }}>
    <div className="runs-list-head"><h2>Runs</h2>
      <Button variant="primary" size={30} onClick={() => newRun()} aria-keyshortcuts="Control+N">New run</Button></div>
    <SearchField label="Filter runs" placeholder="Filter runs" value={query} onChange={setQuery} />
    {error && runs.length > 0 && <p className="sidebar-note error" role="alert">Couldn’t refresh runs. Showing the last known list.</p>}
    <div className="run-list" aria-label="Recorded runs">{content}</div>
    <span className="sr-only" role="status">{notice}</span>
    {notice && <p className="sidebar-note sidebar-notice" aria-hidden="true">{notice}</p>}
    <Crew run={runs.find(run => run.runId === active)} target={agentTarget} />
    {menu && <RunMenu menu={menu} close={closeMenu} onAction={runAction} />}
  </aside><ResizeHandle direction="vertical" value={layout.sidebarWidth} min={200} max={420} onChange={sidebarWidth => updateLayout({ sidebarWidth })} /></>;
}
