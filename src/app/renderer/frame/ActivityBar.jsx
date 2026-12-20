import React from 'react';
import { Icon } from '../../design/Icon.js';
export { railCurrent, railSelect } from './rail-model.mjs';

// Spec order; Settings sits at the bottom. Models opens the connection screen until the Models screens (UI-27 to UI-29) land.
const destinations = [['runs', 'Runs', 'runs'], ['review', 'Review', 'review'], ['crews', 'Crews', 'crews'], ['agents', 'Agents', 'agents'],
  ['connections', 'Models', 'connections']];

const RAIL = [['home', 'Home'], ['runs', 'Runs'], ['review', 'Review'], ['crews', 'Crews'], ['connections', 'Models']];

export function Rail({ current, select, waiting = 0 }) {
  const item = ([id, name]) => {
    const label = id === 'review' && waiting ? name + ', ' + waiting + ' waiting' : name;
    return <button key={id} className="rc-rail-item" aria-label={label} title={name} aria-pressed={current === id} data-section={id}
      onClick={() => select(id)}><Icon name={id} size={20} />
      {id === 'review' && waiting > 0 && <span className="rc-rail-badge" aria-hidden="true">{waiting > 99 ? '99+' : waiting}</span>}
    </button>;
  };
  return <nav className="rc rc-rail" aria-label="Sections" data-focus-region>
    {RAIL.map(item)}<span className="rc-rail-spacer" />{item(['settings', 'Settings'])}
  </nav>;
}

// Native's navigation pane (RD-11 replaces it with the Native board's own sidebar).
export function ActivityBar({ expanded, section, setSection, waiting = 0, onToggle }) {
  const item = ([id, name, icon]) => {
    const label = id === 'review' && waiting ? name + ', ' + waiting + ' waiting' : name;
    return <button key={id} aria-label={label} aria-pressed={section === id} title={label} onClick={() => setSection(id)} data-section={id}>
      <Icon name={icon} size={20} />{expanded && <span>{name}</span>}
      {id === 'review' && waiting > 0 && <span className="activity-badge" aria-hidden="true">{waiting > 99 ? '99+' : waiting}</span>}
    </button>;
  };
  return <nav className={expanded ? 'activity-bar expanded' : 'activity-bar'} aria-label="Navigation pane" data-focus-region>
    <button className="nav-toggle" aria-label={expanded ? 'Collapse navigation pane' : 'Expand navigation pane'} aria-expanded={expanded}
      onClick={onToggle}><span aria-hidden="true">☰</span></button>
    {[['home', 'Home', 'home'], ...destinations].map(item)}
    <span className="activity-spacer" />{item(['settings', 'Settings', 'settings'])}
    <span className="local-indicator" title="Local desktop">RC</span>
  </nav>;
}
