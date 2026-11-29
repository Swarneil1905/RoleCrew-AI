import React from 'react';
import { Icon } from '../../design/Icon.js';

const destinations = [['runs', 'Runs'], ['crews', 'Crews'], ['connections', 'Connections'], ['settings', 'Settings']];

export function ActivityBar({ native, expanded, section, setSection }) {
  return <nav className={native && expanded ? 'activity-bar expanded' : 'activity-bar'}
    aria-label={native ? 'Navigation pane' : 'Activity bar'} data-focus-region>
    {destinations.map(([id, name]) =>
      <button key={id} aria-label={name} aria-pressed={section === id} title={name} onClick={() => setSection(id)}>
        <Icon name={id} size={20} />{native && expanded && <span>{name}</span>}
      </button>)}
    <span className="activity-spacer" /><span className="local-indicator" title="Local desktop">RC</span>
  </nav>;
}
