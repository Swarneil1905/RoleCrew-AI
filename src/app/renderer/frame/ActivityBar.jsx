import React from 'react';
import { Icon } from '../../design/Icon.js';

// Spec order; Settings sits at the bottom. Models opens the connection screen until the Models screens (UI-27 to UI-29) land.
const destinations = [['runs', 'Runs', 'runs'], ['review', 'Review', 'review'], ['crews', 'Crews', 'crews'], ['agents', 'Agents', 'agents'],
  ['connections', 'Models', 'connections']];

export function ActivityBar({ native, expanded, section, setSection, waiting = 0, onToggle }) {
  const items = native ? [['home', 'Home', 'home'], ...destinations] : destinations;
  const item = ([id, name, icon]) => {
    const label = id === 'review' && waiting ? name + ', ' + waiting + ' waiting' : name;
    return <button key={id} aria-label={label} aria-pressed={section === id} title={label} onClick={() => setSection(id)} data-section={id}>
      <Icon name={icon} size={20} />{native && expanded && <span>{name}</span>}
      {id === 'review' && waiting > 0 && <span className="activity-badge" aria-hidden="true">{waiting > 99 ? '99+' : waiting}</span>}
    </button>;
  };
  return <nav className={native && expanded ? 'activity-bar expanded' : 'activity-bar'}
    aria-label={native ? 'Navigation pane' : 'Activity bar'} data-focus-region>
    {native && <button className="nav-toggle" aria-label={expanded ? 'Collapse navigation pane' : 'Expand navigation pane'} aria-expanded={expanded}
      onClick={onToggle}><span aria-hidden="true">☰</span></button>}
    {items.map(item)}
    <span className="activity-spacer" />{item(['settings', 'Settings', 'settings'])}
    <span className="local-indicator" title="Local desktop">RC</span>
  </nav>;
}
