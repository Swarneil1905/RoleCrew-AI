import React, { useMemo, useState } from 'react';
import { Icon } from '../design/Icon.js';
import { ProviderMark } from '../design/ProviderMark.js';
import { attention, groups, summary } from './mission-model.mjs';
import { tone } from './layouts/native-model.mjs';
import './mission.css';

// All live runs at a glance: every agent with what it is doing, and what needs the owner.
export function MissionControl({ runs, client, refresh, onNewRun, openRun }) {
  const [state, setState] = useState({ busy: false, error: '' });
  const stats = useMemo(() => summary(runs), [runs]);
  const live = useMemo(() => groups(runs), [runs]);
  const items = useMemo(() => attention(runs), [runs]);
  async function pauseAll() {
    setState({ busy: true, error: '' });
    try {
      await Promise.all(runs.filter(run => run.state === 'running').map(run => client.request('runs.pause', { runId: run.runId })));
      await refresh?.(); setState({ busy: false, error: '' });
    } catch (reason) { setState({ busy: false, error: reason?.message || 'Could not pause every run.' }); }
  }
  return <div className="mission">
    <header className="mission-bar">
      <h1>All crews</h1>
      <p className="mission-stats" aria-label="Summary">
        <span><b>{stats.active}</b> running</span><span className={stats.waiting ? 'is-waiting' : undefined}><b>{stats.waiting}</b> waiting for you</span>
        <span className={stats.stalled ? 'is-danger' : undefined}><b>{stats.stalled}</b> stalled</span>
        {stats.spent && <span><b>{stats.spent}</b> spent today</span>}</p>
      <span className="mission-spacer" />
      <button onClick={() => onNewRun?.()}>New run</button>
      <button disabled={state.busy || !stats.active} onClick={pauseAll}>Pause all</button>
    </header>
    {state.error && <p role="alert" className="error">{state.error}</p>}
    <div className="mission-body">
      <main className="mission-crews">
        {live.length === 0 && <p className="muted">Nothing is running. Start a run to see its agents here.</p>}
        {live.map(({ run, title, meta, cards }) => <section key={run.runId} aria-label={title}>
          <h2><button className="row-link" onClick={() => openRun?.(run, 'thread')}>{title}</button><span>{meta}</span></h2>
          <ul className="mission-cards">{cards.map(card => <li key={card.agentId} className={'mission-card state-' + card.status.icon}>
            <div className="mission-card-head"><ProviderMark provider={card.runtime} size={20} decorative />
              <span className="mission-who"><strong>{card.name}</strong><small>{card.model || 'Model unknown'}</small></span>
              <span className={'mission-state state-' + card.status.icon}><Icon name={card.status.icon} />{card.status.label}</span></div>
            <p>{card.line}</p>
            <div className="mission-card-foot"><span className="kind-badge">{card.kind}</span>
              {card.writes && <span className="kind-badge writer">Writer</span>}</div>
          </li>)}</ul></section>)}
      </main>
      <aside className="mission-attention" aria-label="Needs attention"><h2>Needs attention</h2>
        {items.length === 0 && <p className="muted">Nothing needs you right now.</p>}
        {items.map(item => <div key={item.key} className={'mission-note tone-' + item.tone}><strong>{item.kind}</strong><p>{item.text}</p>
          <button onClick={() => openRun?.(item.run, item.tab)}>{item.action}</button></div>)}
      </aside>
    </div>
  </div>;
}
export { tone };
