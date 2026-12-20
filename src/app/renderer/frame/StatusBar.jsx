import React, { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { Status } from './controls.jsx';
import { budgetMeter, crewCount, fitCount, providerName } from '../status-model.mjs';
import { allChecks, healthItems, onCheck, recordCheck } from '../connection-checks.mjs';
import { checkedLabel } from '../models/models-model.mjs';

// Per-connection health for the status bar. Cores without connections.list report connections as not set up.
// Each check goes into the window's one record of checks (QA-13), which Models reads and writes too, so a later test
// in Models updates the bar as well.
export function useConnectionHealth(client, connected) {
  const [list, setList] = useState(null);
  const [checks, setChecks] = useState(allChecks);
  useEffect(() => onCheck(() => setChecks(allChecks())), []);
  useEffect(() => {
    if (!connected) return;
    let active = true;
    client.request('connections.list', {}).then(async ({ connections }) => {
      await Promise.all(connections.map(connection => client.request('connections.test', { connectionId: connection.connectionId })
        .then(result => result, reason => ({ reachable: false, message: reason?.message || '' }))
        .then(result => { if (active) recordCheck(connection.connectionId, result); })));
      if (active) setList(connections);
    }, () => { if (active) setList('unavailable'); });
    return () => { active = false; };
  }, [connected, client]);
  if (list === 'unavailable') return { state: 'unavailable', connections: [] };
  return list ? { state: 'ready', connections: healthItems(list, checks) } : { state: 'loading', connections: [] };
}

const LOCAL = new Set(['ollama']);
const tone = item => !item.checked ? undefined : item.reachable ? 'ok' : 'failed';
// v0.3 (RD-04): a dot and a name per connection; a reachable local provider also says how many models it has.
export function healthLabel(item) {
  const name = providerName(item.provider);
  if (!LOCAL.has(item.provider) || !item.reachable || !(item.modelCount > 0)) return name;
  return `${name} · ${item.modelCount} ${item.modelCount === 1 ? 'model' : 'models'}`;
}
// Shown only when every connection is local, so no run can charge anything.
export const allLocal = health => health.state === 'ready' && health.connections.length > 0
  && health.connections.every(item => LOCAL.has(item.provider));

function Health({ connected, loading, health }) {
  const core = <span className="health-item"><span className="status-dot" data-tone={connected ? 'ok' : 'failed'} />Core
    <span className="sr-only">{connected ? ' connected' : loading ? ' connecting' : ' needs attention'}</span></span>;
  if (health.state !== 'ready') return <>{core}{health.state === 'unavailable' && <span className="muted">Connections not set up</span>}</>;
  return <>{core}{health.connections.map(item => <span key={item.connectionId} className="health-item"
    title={[item.message, checkedLabel(item.checkedAt)].filter(Boolean).join('. ') || undefined}>
    <span className="status-dot" data-tone={tone(item)} />{healthLabel(item)}
    <span className="sr-only">{!item.checked ? ' checking' : item.reachable ? ' reachable' : ' unreachable'}</span></span>)}</>;
}

// Items keep their order; when the bar is too narrow they collapse from the right into a More menu, so it never wraps.
export function StatusBar({ run, connected, loading, health = { state: 'loading', connections: [] }, open }) {
  const meter = budgetMeter(run);
  const items = [
    run && { id: 'branch', label: 'Branch ' + (run.worktreeBranch || 'none yet') + '. Open Diff', onClick: () => open('diff'),
      content: <><span aria-hidden="true">⎇</span>{run.worktreeBranch || 'No worktree yet'}</> },
    run && { id: 'state', label: null, onClick: () => open('thread'), content: <Status run={run} /> },
    run && { id: 'crew', label: crewCount(run) + '. Open Inspector', onClick: () => open('inspector'), content: crewCount(run) },
    meter && { id: 'budget', label: 'Budget ' + meter.label + '. Open Ledger spend', onClick: () => open('ledger'),
      content: <span className={'budget-meter budget-' + meter.level}>{meter.ratio != null && <meter min={0} max={1} value={Math.min(1, meter.ratio)}
        low={0.5} high={0.9} optimum={0} aria-hidden="true" />}{meter.label}</span> },
    { id: 'health', label: null, onClick: () => open('connections'), content: <Health connected={connected} loading={loading} health={health} /> }
  ].filter(Boolean);
  const bar = useRef(null), measure = useRef(null), more = useRef(null), menuList = useRef(null);
  const [visible, setVisible] = useState(items.length);
  const [menu, setMenu] = useState(false);
  const fit = () => {
    if (!bar.current || !measure.current) return;
    const widths = [...measure.current.children].map(child => child.getBoundingClientRect().width);
    setVisible(fitCount(widths, bar.current.clientWidth, more.current?.getBoundingClientRect().width || 72));
  };
  useLayoutEffect(fit);
  useEffect(() => { if (menu) menuList.current?.querySelector('button')?.focus(); }, [menu]);
  useEffect(() => {
    const observer = new ResizeObserver(fit);
    observer.observe(bar.current);
    return () => observer.disconnect();
  }, []);
  const hidden = items.slice(visible);
  const button = (item, props = {}) => <button key={item.id} data-status={item.id} data-health={item.id === 'health' ? health.state : undefined}
    aria-label={item.label || undefined}
    onClick={() => { setMenu(false); item.onClick(); }} {...props}>{item.content}</button>;
  function menuKey(event) {
    const entries = [...event.currentTarget.querySelectorAll('button')];
    const at = entries.indexOf(document.activeElement);
    const next = { ArrowDown: at + 1, ArrowUp: at - 1, Home: 0, End: entries.length - 1 }[event.key];
    if (next != null) { event.preventDefault(); entries[(next + entries.length) % entries.length].focus(); }
    if (event.key === 'Escape') { event.preventDefault(); setMenu(false); more.current?.focus(); }
  }
  return <footer className="status-bar" aria-label="Status bar" data-focus-region ref={bar}>
    <div className="status-measure" ref={measure} aria-hidden="true" inert="">{items.map(item => button(item, { tabIndex: -1 }))}</div>
    {items.slice(0, visible).map(item => button(item))}
    <span className="status-spacer" />
    {allLocal(health) && <span className="status-local">Local · no charge</span>}
    {hidden.length > 0 && <div className="status-more">
      <button ref={more} aria-haspopup="menu" aria-expanded={menu} aria-label={'More status, ' + hidden.length + ' items'}
        onClick={() => setMenu(!menu)}>More ({hidden.length})</button>
      {menu && <div role="menu" aria-label="More status" className="menu-popup status-menu" onKeyDown={menuKey}
        ref={menuList}>{hidden.map(item => button(item, { role: 'menuitem' }))}</div>}
    </div>}
  </footer>;
}
