import React from 'react';
import { ProviderMark } from '../../design/ProviderMark.js';
import { describeCrew, modeLabel, singleCard } from './new-run-model.mjs';

// One card per way to start: a single agent, then every saved crew. Each shows who is in it and how they work together.
export function CrewCards({ cards, selected, onSelect }) {
  return <div className="nr-cards" role="radiogroup" aria-label="Crew">
    {[singleCard, ...cards].map(card => <button type="button" role="radio" key={card.id || 'single'} aria-checked={card.id === selected}
      className="nr-card" onClick={() => onSelect(card.id)}>
      <strong>{card.name}</strong>
      {describeCrew(card) && <span className="nr-card-desc">{describeCrew(card)}</span>}
      <span className="nr-meta">
        {card.members.some(m => m.mark) && <span className="nr-marks" aria-hidden="true">
          {card.members.filter(m => m.mark).map(m => <ProviderMark key={m.agent} provider={m.mark} size={16} decorative />)}</span>}
        <small>{modeLabel(card.mode) || 'Crew file needs fixing'}</small></span>
    </button>)}
  </div>;
}
