import React from 'react';
import { Icon } from '../../design/Icon.js';

// Spec order; Settings sits at the bottom. Models opens the connection screen until the Models screens (UI-27 to UI-29) land.
const destinations = [['runs', 'Runs', 'runs'], ['review', 'Review', 'review'], ['crews', 'Crews', 'crews'], ['agents', 'Agents', 'agents'],
  ['connections', 'Models', 'connections']];

const RAIL = [['home', 'Home'], ['runs', 'Runs'], ['review', 'Review'], ['crews', 'Crews'], ['connections', 'Models']];

// v0.3 rail (RD-04), matching docs/design/mockups/v0.3/01-run. Home is the welcome page of Runs; Runs is on while a run is open.
export function railCurrent(section, active) { return section === 'runs' ? (active === 'welcome' ? 'home' : 'runs') : section; }
export function railSelect(id, { active, navigation, setSection, dispatch }) {
  if (id === 'home') { setSection('runs'); dispatch({ type: 'welcome' }); return; }
  setSection(id);
  const last = navigation.openRuns.at(-1);
  if (id === 'runs' && active === 'welcome' && last) dispatch({ type: 'openRun', runId: last.runId });
}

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
