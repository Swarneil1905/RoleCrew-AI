import React from 'react';
import { Chip } from '../../design/components.jsx';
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

export function ActivityBar({ expanded, section, setSection, waiting = 0, onToggle }) {
  const item = ([id, name, icon]) => {
    const label = id === 'review' && waiting ? name + ', ' + waiting + ' waiting' : name;
    return <button key={id} aria-label={label} aria-pressed={section === id} title={label} onClick={() => setSection(id)} data-section={id}>
      {expanded ? <span>{name}</span> : <Icon name={icon} size={20} />}
      {id === 'review' && waiting > 0 && <Chip tone="waiting">{waiting}</Chip>}
    </button>;
  };
  return <nav className={expanded ? 'rc native-nav expanded' : 'rc native-nav'} aria-label="Navigation pane" data-focus-region>
    <button className="nav-toggle" aria-label={expanded ? 'Collapse navigation pane' : 'Expand navigation pane'} aria-expanded={expanded}
      title={expanded ? 'Collapse navigation pane' : 'Expand navigation pane'} onClick={onToggle}>
      <img src="../brand/rolecrew.png" alt="" />{expanded && <span>RoleCrew AI</span>}
    </button>
    {[['home', 'Home', 'home'], ...destinations].map(item)}
    <span className="activity-spacer" />{item(['settings', 'Settings', 'settings'])}
  </nav>;
}
