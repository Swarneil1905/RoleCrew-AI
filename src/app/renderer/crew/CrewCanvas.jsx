import React, { useRef, useState } from 'react';
import { ProviderMark } from '../../design/ProviderMark.js';
import { cardFor, edgeLabel, rulesText } from './crew-model.mjs';

function Card({ card, selected, onSelect, onMakeMain, onRemove }) {
  return <div className="crew-card" data-main={card.isMain || undefined} data-card={card.agent} aria-current={selected || undefined}>
    <button className="crew-card-edit" aria-label={'Edit ' + card.agent} aria-pressed={selected} onClick={() => onSelect(card.agent)}>
      <span className="crew-card-head">{card.mark && <ProviderMark provider={card.mark} size={24} decorative />}
        <strong>{card.agent}</strong></span>
      <span className="crew-card-sub">{card.subtitle}</span>
      <span className="crew-badges">{card.badges.map(text => <span key={text}>{text}</span>)}</span>
    </button>
    {!card.isMain && <span className="crew-card-actions">
      <button aria-label={'Make ' + card.agent + ' main agent'} onClick={() => onMakeMain(card.agent)}>Make main</button>
      <button aria-label={'Remove ' + card.agent} onClick={() => onRemove(card.agent)}>Remove</button></span>}
  </div>;
}

// The crew drawn with positioned elements: the main agent on top, subagents below, a labelled edge to each.
export function CrewCanvas({ data, selected, onSelect, onMakeMain, onRemove, onDrop }) {
  const root = useRef(null);
  const [over, setOver] = useState(false);
  const workers = data.subagents;
  const move = event => {
    const edits = [...root.current.querySelectorAll('.crew-card-edit')];
    const at = edits.indexOf(document.activeElement);
    if (at < 0) return;
    const target = { ArrowDown: at === 0 ? 1 : -1, ArrowUp: at > 0 ? 0 : -1, ArrowRight: at > 0 ? at + 1 : -1, ArrowLeft: at > 1 ? at - 1 : -1 }[event.key];
    if (target == null) return;
    event.preventDefault();
    edits[target]?.focus();
  };
  return <section className="crew-canvas" aria-label="Crew canvas" ref={root} onKeyDown={move} data-over={over || undefined}
    onDragOver={event => { event.preventDefault(); setOver(true); }} onDragLeave={() => setOver(false)}
    onDrop={event => { event.preventDefault(); setOver(false); const id = event.dataTransfer.getData('text/plain'); if (id) onDrop(id); }}>
    <div className="crew-tree">
      {data.main.agent ? <Card card={cardFor(data.main, true)} selected={selected === data.main.agent} onSelect={onSelect} />
        : <p className="muted crew-empty">Add an agent from the library to be the main agent.</p>}
      {workers.length > 0 && <ul className="crew-workers">{workers.map(member => <li key={member.agent}>
        <span className="crew-edge">{edgeLabel(data.mode, member)}</span>
        <Card card={cardFor(member, false)} selected={selected === member.agent} onSelect={onSelect} onMakeMain={onMakeMain} onRemove={onRemove} />
      </li>)}</ul>}
      {data.main.agent && workers.length === 0 && <p className="muted crew-empty">Add a subagent from the library.</p>}
    </div>
    <p className="crew-rules"><strong>Rules for this crew</strong>{rulesText(data)}</p>
  </section>;
}
