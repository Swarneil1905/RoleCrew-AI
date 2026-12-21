import React, { useState } from 'react';
import { categories, searchSettings, settingDefs, shortcutRows } from '../settings-model.mjs';
import { commands, shortcutLabel } from '../commands.js';
import { SettingRow } from './SettingRow.jsx';
import { SearchField } from '../../design/components.jsx';
import { General } from './General.jsx';
import './settings.css';

const groups = defs => defs.reduce((all, def) => {
  const last = all[all.length - 1];
  if (last?.name === def.section) last.defs.push(def); else all.push({ name: def.section, defs: [def] });
  return all;
}, []);

function Shortcuts({ rows }) {
  return <section aria-labelledby="shortcuts-heading"><h3 id="shortcuts-heading">Shortcuts</h3>
    {rows.map(row => <div className="setting-row" key={row.id}><div className="setting-text"><span className="setting-label">{row.label}</span></div>
      <div className="setting-control"><kbd>{row.keys}</kbd></div></div>)}</section>;
}

export function Settings(appearance) {
  const [category, setCategory] = useState('general');
  const [query, setQuery] = useState('');
  const searching = query.trim() !== '';
  const shortcuts = shortcutRows(commands, shortcutLabel);
  const words = query.toLowerCase().split(/\s+/).filter(Boolean);
  const found = searching ? searchSettings(query) : settingDefs.filter(def => def.category === category);
  const keys = category === 'keyboard' && !searching ? shortcuts
    : searching ? shortcuts.filter(row => words.every(word => `${row.label} ${row.keys} keyboard shortcut`.toLowerCase().includes(word))) : [];
  const title = searching ? 'Search results' : categories.find(item => item.id === category).label;
  return <div className="rc settings-page">
    <div className="settings-body">
      <nav aria-label="Settings categories" className="settings-nav">
        <h1>Settings</h1>
        <SearchField iconSize={14} label="Search settings" placeholder="Search settings" value={query} onChange={setQuery} />
        {categories.map(item => <button key={item.id} aria-current={!searching && item.id === category ? 'page' : undefined}
          onClick={() => { setQuery(''); setCategory(item.id); }}>{item.label}</button>)}
      </nav>
      <div key={title} className="settings-scroll" role="region" aria-label={title + ' settings'} tabIndex={0}>
        {category === 'general' && !searching ? <General {...appearance} /> : <section className="settings-content" aria-label={title}>
        <h2>{title}</h2>
        {/* A section whose first row has the same name shows that row's label only (ANTI-SLOP rule 5). */}
        {groups(found).map(group => <section key={group.name} aria-label={group.name}>{group.defs[0].label !== group.name && <h3>{group.name}</h3>}
          {group.defs.map(def => <SettingRow key={def.id} def={def} appearance={appearance} />)}</section>)}
        {keys.length > 0 && <Shortcuts rows={keys} />}
        {searching && found.length === 0 && keys.length === 0 && <p role="status" className="muted">No settings match “{query.trim()}”.</p>}
        </section>}
      </div>
    </div>
  </div>;
}
