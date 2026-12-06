import React, { useCallback, useEffect, useRef, useState } from 'react';
import { CliAgents } from './CliAgents.jsx';
import { LocalModels } from './LocalModels.jsx';
import { ProviderList } from './ProviderList.jsx';
import { ProviderSheet } from './ProviderSheet.jsx';
import { ModelsTable } from './ModelsTable.jsx';
import { providerCatalog } from './models-model.mjs';
import './models.css';

export function Models({ client, connected }) {
  const [connections, setConnections] = useState(null);
  const [models, setModels] = useState([]);
  const [tests, setTests] = useState({});
  const [selected, setSelected] = useState(null);
  const [managing, setManaging] = useState(null);
  const [error, setError] = useState('');
  const [tab, setTab] = useState('providers');
  const load = useCallback(async () => {
    try {
      const [list, catalog] = await Promise.all([client.request('connections.list', {}), client.request('models.list', {})]);
      setConnections(list.connections); setModels(catalog.models); setError('');
    } catch (reason) { setError(reason?.message || 'Could not reach the core.'); }
  }, [client]);
  useEffect(() => { if (connected) load(); }, [connected, load]);
  // The local Ollama connection is checked once on open; cloud providers are only called when you press Test.
  const probed = useRef(false);
  useEffect(() => {
    if (probed.current || !connections?.some(item => item.connectionId === 'ollama')) return;
    probed.current = true;
    client.request('connections.test', { connectionId: 'ollama' }).then(result => { record('ollama', result); return load(); }, () => {});
  }, [connections]);
  const counts = models.reduce((all, m) => ({ ...all, [m.connectionId]: (all[m.connectionId] || 0) + 1 }), {});
  const record = (id, result) => setTests(previous => ({ ...previous, [id]: result }));
  const toggle = async ({ connectionId, modelId }, enabled) => {
    await client.request('models.setEnabled', { connectionId, modelId, enabled });
    await load();
  };
  const price = async ({ connectionId, modelId }, inputPerMillion, outputPerMillion) => {
    await client.request('prices.set', { connectionId, modelId, inputPerMillion, outputPerMillion });
    await load();
  };
  const provider = providerCatalog.find(p => p.id === managing);
  const current = providerCatalog.find(p => p.id === selected);
  return <div className="models-page"><div className="eyebrow">MODELS</div><h1>Models</h1>
    <p className="muted">Choose where each agent's model runs. Keys are kept in Windows Credential Manager and never shown here.</p>
    <div role="tablist" aria-label="Models sections">{[['providers', 'Providers'], ['local', 'Local models'], ['cli', 'CLI agents']].map(([id, label]) =>
      <button key={id} role="tab" id={'models-tab-' + id} aria-selected={tab === id} onClick={() => setTab(id)}>{label}</button>)}</div>
    {error && <div role="alert" className="error">{error} <button onClick={load}>Retry</button></div>}
    {tab === 'cli' && <CliAgents client={client} connected={connected} />}
    {tab === 'local' && <LocalModels client={client} connected={connected} onChanged={load} />}
    {tab === 'providers' && !error && connections === null && <p role="status" className="muted">Loading providers…</p>}
    {tab === 'providers' && connections && <ProviderList connections={connections} tests={tests} counts={counts} selected={selected}
      onSelect={setSelected} onManage={setManaging} />}
    {tab === 'providers' && current && <><h2 className="models-heading">{current.name} models</h2>
      <ModelsTable models={models.filter(m => m.connectionId === current.id)} onToggle={toggle} onPrice={price} /></>}
    {provider && <ProviderSheet key={provider.id} provider={provider} connection={connections?.find(c => c.connectionId === provider.id)}
      test={tests[provider.id]} client={client} onChanged={load} onTested={record} onClose={() => setManaging(null)} />}
  </div>;
}
