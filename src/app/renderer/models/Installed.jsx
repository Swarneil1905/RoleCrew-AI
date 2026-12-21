import React, { useState } from 'react';
import { Button, Card, Chip, ModelStrength, SearchField, Segmented, Switch } from '../../design/components.jsx';
import { checkedLabel, contextLabel, filterModels, installedStats, priceLabel, providerStatus } from './models-model.mjs';
import { strength } from '../newrun/launch-model.mjs';
import { useNow } from '../use-now.js';

const filters = ['All', 'Tools', 'Vision'].map(label => ({ label, value: label.toLowerCase() }));

function InstalledRow({ model, toggle }) {
  const [saving, setSaving] = useState(false);
  const [error, report] = useState('');
  async function change(enabled) {
    setSaving(true); report('');
    try { await toggle(model, enabled); }
    catch (reason) { report(reason.message || 'Could not save this model choice.'); }
    finally { setSaving(false); }
  }
  const name = model.name.replace(/:latest$/, '');
  return <div role="row" data-embedding={model.embeddingsOnly || undefined}>
    <span role="cell"><ModelStrength level={strength(model)} label="" /></span>
    <span role="rowheader" className="rc-mono" title={model.modelId}>{name}{error && <span role="alert">{error}</span>}</span>
    <span role="cell">{model.supportsTools && <Chip>Tools</Chip>}{model.supportsVision && <Chip>Vision</Chip>}</span>
    <span role="cell">{contextLabel(model.contextWindow)}</span>
    <span role="cell" data-price={model.location}>{model.embeddingsOnly ? 'Embeddings only' : priceLabel(model).text}</span>
    <span role="cell">{model.embeddingsOnly ? '—' :
      <Switch large label={'Enable ' + name} checked={model.enabled} disabled={saving} onChange={change} />}</span>
  </div>;
}

export function Installed({ provider, connection, result, models, status, checking, check, download, toggle }) {
  const [query, search] = useState('');
  const [filter, select] = useState('all');
  const stats = installedStats(models, status?.running ? status.models : null);
  const shown = filterModels(models, { query, tools: filter === 'tools', vision: filter === 'vision' });
  const checked = checkedLabel(result?.checkedAt, useNow(15000));
  const detail = [status?.version && 'version ' + status.version, checked.toLowerCase()].filter(Boolean).join(' · ');
  const label = providerStatus(provider, connection, result).label;
  const address = connection.endpoint.replace(/^http:\/\//, '');
  return <>
    <Card className="catalog-summary">
      <span className="catalog-mark" aria-hidden="true">OL</span>
      <div><div><h2>Ollama</h2><Chip tone={result?.reachable ? 'success' : 'neutral'} dot>{label}</Chip></div>
        <div><span className="rc-mono">{address}</span>{detail && ' · ' + detail}</div>
      </div>
      <Button disabled={checking} onClick={check}>{checking ? 'Testing…' : 'Test again'}</Button>
      <Button variant="primary" onClick={download}>Download a model</Button>
    </Card>
    {result && !result.reachable && <p role="alert">{result.message}</p>}
    {result?.reachable && <>
      <div className="catalog-stats">
        {[['Chat models', stats.chat], ['Can use tools', stats.tools], ['Disk used', stats.disk]].map(([title, value]) =>
          <Card key={title}><div className="rc-label">{title}</div><strong>{value}</strong></Card>)}
      </div>
      <Card className="installed">
        <header><h2>Installed</h2><SearchField iconSize={14} placeholder="Search models" label="Search models" value={query} onChange={search} />
          <Segmented label="Filter models" options={filters} value={filter} onChange={select} /></header>
        <div className="installed-scroll">
          <div role="table" aria-label="Installed">
            <div role="row">{['', 'Model', 'Can', 'Context', 'Price', 'On'].map(title => <span role="columnheader" key={title}>{title}</span>)}</div>
            {shown.map(model => <InstalledRow key={model.modelId} model={model} toggle={toggle} />)}
          </div>
        </div>
        {!shown.length && <p role="status">{models.length ? 'No models match these filters.' : checking ? 'Loading models…' :
          'No models listed. Download a model or test again.'}</p>}
      </Card>
    </>}
  </>;
}
