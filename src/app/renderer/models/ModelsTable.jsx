import React, { useState } from 'react';
import { ProviderMark, markFor } from '../../design/ProviderMark.js';
import { contextLabel, filterModels, parsePrice, priceLabel } from './models-model.mjs';

function PriceForm({ model, onSave }) {
  const [input, setInput] = useState('');
  const [output, setOutput] = useState('');
  const [error, setError] = useState('');
  const submit = async event => {
    event.preventDefault();
    const a = parsePrice(input), b = parsePrice(output);
    if (a == null || b == null) return setError('Enter prices in dollars per million tokens, like 0.15.');
    try { await onSave(model, a, b); } catch (reason) { setError(reason?.message || 'Could not save the price.'); }
  };
  return <form className="price-form" onSubmit={submit} aria-label={'Set price for ' + model.name}>
    <input aria-label="Input price per million tokens" value={input} onChange={e => setInput(e.target.value)} placeholder="Input $/M" inputMode="decimal" />
    <input aria-label="Output price per million tokens" value={output} onChange={e => setOutput(e.target.value)} placeholder="Output $/M" inputMode="decimal" />
    <button type="submit">Save price</button>{error && <span role="alert" className="error">{error}</span>}
  </form>;
}

export function ModelsTable({ models, onToggle, onPrice }) {
  const [filters, setFilters] = useState({ query: '', location: null, tools: false, vision: false });
  const [pricing, setPricing] = useState(null);
  const shown = filterModels(models, filters);
  const flip = (key, value) => setFilters(previous => ({ ...previous, [key]: previous[key] === value ? (typeof value === 'boolean' ? false : null) : value }));
  return <section className="models-table" aria-label="Models">
    <div className="model-filters">
      <input type="search" aria-label="Search models" placeholder="Search models" value={filters.query}
        onChange={e => setFilters({ ...filters, query: e.target.value })} />
      {[['Local', 'location', 'local'], ['Cloud', 'location', 'cloud'], ['Tools', 'tools', true], ['Vision', 'vision', true]].map(([label, key, value]) =>
        <button key={label} aria-pressed={filters[key] === value} onClick={() => flip(key, value)}>{label}</button>)}
    </div>
    {shown.length === 0 ? <p role="status" className="muted">
      {models.length ? 'No models match these filters.' : 'No models listed yet. Test the connection to load them.'}</p> :
    <table><thead><tr><th>Model</th><th>Context</th><th>Price in / out per Mtok</th><th>Price source</th><th>On</th></tr></thead>
      <tbody>{shown.map(model => {
        const mark = markFor(model.connectionId, model.modelId), price = priceLabel(model);
        return <tr key={model.connectionId + model.modelId}>
          <td><span className="model-name">{mark && <ProviderMark provider={mark.provider} via={mark.via} size={16} decorative />}{model.name}</span>
            {(model.supportsTools || model.supportsVision) && <span className="model-picker-badges">
              {model.supportsTools && <span>Tools</span>}{model.supportsVision && <span>Vision</span>}</span>}</td>
          <td>{contextLabel(model.contextWindow)}</td><td>{price.known ? `${price.input} / ${price.output}` : price.input}</td>
          <td>{price.source}{' '}{(!price.known || model.priceSource === 'user') && <button onClick={() => setPricing(model.modelId)}>Set price</button>}
            {pricing === model.modelId && <PriceForm model={model} onSave={async (m, a, b) => { await onPrice(m, a, b); setPricing(null); }} />}</td>
          <td><input type="checkbox" role="switch" aria-label={'Enable ' + model.name} checked={model.enabled}
            onChange={e => onToggle(model, e.target.checked)} /></td>
        </tr>;
      })}</tbody></table>}
  </section>;
}
