import React, { useState } from 'react';
import { ProviderMark } from '../../design/ProviderMark.js';
import { cardMark, runtimeChip } from './crew-model.mjs';

export function CrewLibrary({ agents, members, highlight, onAdd, creating, setCreating, agentName, setAgentName, onCreate }) {
  const [query, setQuery] = useState('');
  const shown = agents.filter(id => id.includes(query.trim().toLowerCase()));
  return <section className="crew-library" aria-label="Agent library"><h2>Agents</h2>
    <input type="search" aria-label="Search agents" placeholder="Search agents" value={query} onChange={e => setQuery(e.target.value)} />
    {agents.length === 0 && <p className="muted">Create an agent to start your crew.</p>}
    {agents.length > 0 && shown.length === 0 && <p role="status" className="muted">No agents match.</p>}
    <ul>{shown.map(id => {
      const member = members.find(x => x.agent === id), inCrew = !!member, mark = member && cardMark(member);
      return <li className="crew-library-row" key={id} data-agent-id={id} tabIndex={0} aria-current={highlight === id || undefined}
        onKeyDown={event => { if (event.key === 'Enter' && event.target === event.currentTarget && !inCrew) { event.preventDefault(); onAdd(id); } }}
        draggable={!inCrew} onDragStart={event => { event.dataTransfer.setData('text/plain', id); event.dataTransfer.effectAllowed = 'copy'; }}>
        {mark && <ProviderMark provider={mark} size={20} decorative />}
        <strong>{id}</strong><span className="crew-kind">{inCrew ? runtimeChip(member) : 'agent'}</span>
        {inCrew ? <small>{[member.model, 'In this crew'].filter(Boolean).join(' · ')}</small>
          : <button tabIndex={-1} aria-label={'Add ' + id + ' as subagent'} onClick={() => onAdd(id)}>Add to crew</button>}
      </li>;
    })}</ul>
    {creating ? <form onSubmit={onCreate}>
      <label>New agent name<input required value={agentName} onChange={e => setAgentName(e.target.value)} /></label>
      <div className="crew-actions"><button type="submit">Save agent</button>
        <button type="button" onClick={() => setCreating(false)}>Cancel</button></div></form>
      : <button onClick={() => setCreating(true)}>New agent</button>}
    <p className="muted crew-hint">Drag an agent onto the canvas, or tab to it and press Enter. Agents are Markdown files, so they diff in Git.</p>
  </section>;
}
