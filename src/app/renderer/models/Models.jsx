import React, { useCallback, useEffect, useRef, useState } from 'react';
import { CliAgents } from './CliAgents.jsx';
import { LocalModels } from './LocalModels.jsx';
import { ProviderList } from './ProviderList.jsx';
import { ProviderDetail } from './ProviderDetail.jsx';
import { ModelsTable } from './ModelsTable.jsx';
import { providerCatalog } from './models-model.mjs';
import { allChecks, onCheck, recordCheck } from '../connection-checks.mjs';
import './models.css';

export function Models({ client, connected }) {
  const [connections, setConnections] = useState(null);
  const [models, setModels] = useState([]);
  // Connection checks are shared with the status bar (QA-13): a check either one makes shows in both.
  const [tests, setTests] = useState(allChecks);
  useEffect(() => onCheck(() => setTests(allChecks())), []);
  const [selected, setSelected] = useState('ollama');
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
  const record = (id, result) => recordCheck(id, result);
  const toggle = async ({ connectionId, modelId }, enabled) => {
    await client.request('models.setEnabled', { connectionId, modelId, enabled });
    await load();
  };
  const price = async ({ connectionId, modelId }, inputPerMillion, outputPerMillion) => {
    await client.request('prices.set', { connectionId, modelId, inputPerMillion, outputPerMillion });
    await load();
  };
  const provider = providerCatalog.find(p => p.id === selected);
  const connection = connections?.find(c => c.connectionId === selected);
  return <div className="models-page"><h1>Models</h1>
    <p className="muted">Connect providers, run models on this computer, and check the coding CLIs your crews use.</p>
    <div role="tablist" aria-label="Models sections">{[['providers', 'Providers'], ['local', 'Local models'], ['cli', 'CLI agents']].map(([id, label]) =>
      <button key={id} role="tab" id={'models-tab-' + id} aria-selected={tab === id} onClick={() => setTab(id)}>{label}</button>)}</div>
    {error && <div role="alert" className="error">{error} <button onClick={load}>Retry</button></div>}
    {tab === 'cli' && <CliAgents client={client} connected={connected} />}
    {tab === 'local' && <LocalModels client={client} connected={connected} onChanged={load} />}
    {tab === 'providers' && !error && connections === null && <p role="status" className="muted">Loading providers…</p>}
    {tab === 'providers' && connections && <div className="provider-split">
      <ProviderList connections={connections} tests={tests} selected={selected} onSelect={setSelected} />
      <div className="provider-side">
        <ProviderDetail key={provider.id} provider={provider} connection={connection} test={tests[provider.id]} client={client}
          onChanged={load} onTested={record} />
        {connection && <ModelsTable key={'models-' + provider.id} models={models.filter(m => m.connectionId === provider.id)}
          onToggle={toggle} onPrice={price} />}
      </div>
    </div>}
  </div>;
}
