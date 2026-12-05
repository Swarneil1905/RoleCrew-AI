import React from 'react';
import pkg from '../../package.json';
import { DiagnosticsSettings } from '../DiagnosticsSettings.jsx';

const layouts = [['workbench', 'Workbench', 'Runs, files and panels side by side'], ['native', 'Native', 'One quiet column']];
const themes = [['system', 'Follow system'], ['dark', 'Dark'], ['light', 'Light']];

function Choice({ name, value, options, onChange }) {
  return <div className="setting-choices" role="radiogroup" aria-label={name}>
    {options.map(([id, label, hint]) => <button key={id} role="radio" aria-checked={value === id} aria-label={label}
      className="setting-choice" data-choice={id} onClick={() => onChange(id)}>
      <span className={'setting-thumb thumb-' + id} data-theme={id === 'dark' || id === 'light' ? id : undefined} aria-hidden="true"><i /><i /><i /></span>
      <span>{label}</span>{hint && <small className="muted">{hint}</small>}</button>)}
  </div>;
}

function Control({ def, value, onChange, appearance }) {
  const id = 'setting-' + def.id;
  switch (def.kind) {
    case 'select': return <select id={id} value={value} onChange={event => onChange(event.target.value)}>
      {def.options.map(([option, label]) => <option key={option} value={option}>{label}</option>)}</select>;
    case 'text': return <input id={id} value={value} maxLength={260} autoComplete="off" onChange={event => onChange(event.target.value)} />;
    case 'number': return <input id={id} type="number" min="1" step="1" inputMode="numeric" placeholder="No default" value={value ?? ''}
      onChange={event => onChange(event.target.value === '' ? null : Number(event.target.value))} />;
    case 'toggle': return <input id={id} type="checkbox" role="switch" checked={value} onChange={event => onChange(event.target.checked)} />;
    case 'layout': return <Choice name="Layout" value={appearance.layout.layout} options={layouts} onChange={appearance.changeLayout} />;
    case 'theme': return <Choice name="Theme" value={appearance.layout.theme} options={themes}
      onChange={theme => appearance.updateLayout({ theme })} />;
    case 'action': return <button id={id} onClick={appearance.resetLayout}>{def.action}</button>;
    case 'version': return <span id={id} className="setting-value">{pkg.version}</span>;
    default: return null;
  }
}

export function SettingRow({ def, appearance }) {
  const { settings, updateSettings } = appearance;
  if (def.kind === 'diagnostics') return <div className="setting-row setting-wide" data-setting={def.id}><DiagnosticsSettings /></div>;
  const value = def.store === 'settings' ? settings[def.id] : undefined;
  const labelled = ['select', 'text', 'number', 'toggle', 'action'].includes(def.kind);
  return <div className="setting-row" data-setting={def.id}>
    <div className="setting-text">
      {labelled ? <label htmlFor={'setting-' + def.id}>{def.label}</label> : <span className="setting-label">{def.label}</span>}
      <p className="muted">{def.description}</p>
      {def.restart && <p className="setting-note muted">{def.restart}</p>}
      {def.note && <p className="setting-note muted">{def.note}</p>}
    </div>
    <div className="setting-control">
      <Control def={def} value={value} appearance={appearance} onChange={next => updateSettings({ [def.id]: next })} />
    </div>
  </div>;
}
