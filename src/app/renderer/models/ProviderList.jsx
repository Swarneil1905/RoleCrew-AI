import React from 'react';
import { Button, Card } from '../../design/components.jsx';
import { providerCatalog, providerStatus } from './models-model.mjs';

const marks = { ollama: 'OL', anthropic: 'AN', openrouter: 'OR', openai: 'OA', gemini: 'GE', deepseek: 'DS', kimi: 'KI' };

export function ProviderList({ connections, tests, selected, onSelect }) {
  function row(provider) {
    const id = provider.id;
    const result = tests[id];
    const status = connections && providerStatus(provider, connections.find(item => item.connectionId === id), result);
    const count = id === 'ollama' && result?.reachable ? result.modelCount : null;
    return <button key={id} data-provider-row={id} aria-current={selected === id ? 'page' : undefined} onClick={() => onSelect(id)}>
      <span className="catalog-mark" aria-hidden="true">{marks[id]}</span>
      <span className="catalog-name"><strong>{provider.name}</strong>
        {status && <span className="provider-status">{count == null ? status.label : count + (count === 1 ? ' model' : ' models') + ' · connected'}</span>}
      </span>
      {status && <i data-status={status.id} />}
    </button>;
  }
  const cloud = providerCatalog.filter(provider => provider.location === 'cloud');
  return <nav className="catalog-nav" aria-label="Providers">
    <h1>Models</h1>
    <div className="rc-label">On this computer</div>
    {row(providerCatalog.find(provider => provider.id === 'ollama'))}
    <div className="rc-label">Cloud providers</div>
    {cloud.filter(provider => provider.id === 'anthropic').map(row)}
    {cloud.filter(provider => provider.id !== 'anthropic').map(row)}
    <div className="catalog-links">{[['local', 'Local models'], ['cli', 'CLI agents']].map(([id, label]) =>
      <Button key={id} variant="ghost" aria-current={selected === id ? 'page' : undefined} onClick={() => onSelect(id)}>{label}</Button>)}</div>
    <Card>Cloud calls leave this computer and may be billed to your account.</Card>
  </nav>;
}
