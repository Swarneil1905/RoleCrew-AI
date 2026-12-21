import React, { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { BudgetMeter, Status } from './controls.jsx';
import { allLocal, budgetMeter, crewCount, fitCount, healthLabel } from '../status-model.mjs';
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

const tone = item => !item.checked ? undefined : item.reachable ? 'ok' : 'failed';

function Health({ connected, loading, health }) {
  const core = <span className="health-item"><span className="rc-status-dot" data-tone={connected ? 'ok' : 'failed'} />Core
    <span className="sr-only">{connected ? ' connected' : loading ? ' connecting' : ' needs attention'}</span></span>;
  if (health.state !== 'ready') return <>{core}{health.state === 'unavailable' && <span className="muted">Connections not set up</span>}</>;
  return <>{core}{health.connections.map(item => <span key={item.connectionId} className="health-item"
    title={[item.message, checkedLabel(item.checkedAt)].filter(Boolean).join('. ') || undefined}>
    <span className="rc-status-dot" data-tone={tone(item)} />{healthLabel(item)}
    <span className="sr-only">{!item.checked ? ' checking' : item.reachable ? ' reachable' : ' unreachable'}</span></span>)}</>;
}

// Items keep their order; when the bar is too narrow they collapse from the right into a More menu, so it never wraps.
// v0.3 Workbench (RD-05) shows the run's state and crew in the run header and its branch in Changes, so only Native lists them here.
export function StatusBar({ run, connected, loading, health = { state: 'loading', connections: [] }, open, runItems = true }) {
  const meter = budgetMeter(run);
  const items = [
    run && runItems && { id: 'branch', label: 'Branch ' + (run.worktreeBranch || 'none yet') + '. Open Diff', onClick: () => open('diff'),
      content: <><span aria-hidden="true">⎇</span>{run.worktreeBranch || 'No worktree yet'}</> },
    run && runItems && { id: 'state', label: null, onClick: () => open('thread'), content: <Status run={run} /> },
    run && runItems && { id: 'crew', label: crewCount(run) + '. Open Inspector', onClick: () => open('inspector'), content: crewCount(run) },
    meter && runItems && { id: 'budget', label: 'Budget ' + meter.label + '. Open Ledger spend', onClick: () => open('ledger'),
      content: <BudgetMeter meter={meter} /> },
    { id: 'health', label: null, onClick: () => open('connections'), content: <Health connected={connected} loading={loading} health={health} /> }
  ].filter(Boolean);
  const bar = useRef(null), measure = useRef(null), more = useRef(null), menuList = useRef(null), local = useRef(null);
  const [visible, setVisible] = useState(items.length);
  const [menu, setMenu] = useState(false);
  const fit = () => {
    if (!bar.current || !measure.current) return;
    // Items are laid out with a flex gap, beside padding and the Local label, so each takes its width plus one gap.
    const style = getComputedStyle(bar.current), gap = parseFloat(style.columnGap) || 0;
    const reserved = parseFloat(style.paddingLeft) + parseFloat(style.paddingRight) + (local.current ? local.current.getBoundingClientRect().width + gap : 0);
    const widths = [...measure.current.children].map(child => child.getBoundingClientRect().width + gap);
    setVisible(fitCount(widths, bar.current.clientWidth - reserved, (more.current?.getBoundingClientRect().width || 72) + gap));
  };
  useLayoutEffect(fit);
  useEffect(() => { if (menu) menuList.current?.querySelector('button')?.focus(); }, [menu]);
  useEffect(() => {
    const observer = new ResizeObserver(fit);
    observer.observe(bar.current);
    return () => observer.disconnect();
  }, []);
  const hidden = items.slice(visible);
  const button = (item, props = {}) => <button key={item.id}
    data-status={item.id} data-health={item.id === 'health' ? health.state : undefined}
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
    {!runItems && meter?.inFooter && <button className="status-local" ref={local} onClick={() => open('ledger')}
      aria-label={meter.label + '. Open Ledger spend'}>{meter.label}</button>}
    {allLocal(health) && !meter && <span className="status-local" ref={local}>Local · no charge</span>}
    {hidden.length > 0 && <div className="status-more">
      <button ref={more} aria-haspopup="menu" aria-expanded={menu} aria-label={'More status, ' + hidden.length + ' items'}
        onClick={() => setMenu(!menu)}>More ({hidden.length})</button>
      {menu && <div role="menu" aria-label="More status" className="menu-popup status-menu" onKeyDown={menuKey}
        ref={menuList}>{hidden.map(item => button(item, { role: 'menuitem' }))}</div>}
    </div>}
  </footer>;
}
