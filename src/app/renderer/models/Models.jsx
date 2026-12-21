import React, { useCallback, useEffect, useState } from 'react';
import { CliAgents } from './CliAgents.jsx';
import { LocalModels } from './LocalModels.jsx';
import { ProviderList } from './ProviderList.jsx';
import { ProviderDetail } from './ProviderDetail.jsx';
import { ModelsTable } from './ModelsTable.jsx';
import { providerCatalog } from './models-model.mjs';
import { allChecks, notifyCatalogChange, onCheck, recordCheck } from '../connection-checks.mjs';
import { Installed } from './Installed.jsx';
import './models.css';
import './catalog.css';

export function Models({ client, connected }) {
  const [connections, setConnections] = useState(null);
  const [models, setModels] = useState([]);
  // Connection checks are shared with the status bar (QA-13): a check either one makes shows in both.
  const [tests, setTests] = useState(allChecks);
  useEffect(() => onCheck(() => setTests(allChecks())), []);
  const [selected, setSelected] = useState('ollama');
  const [error, setError] = useState('');
  const [status, setStatus] = useState(null);
  const [checking, setChecking] = useState(false);
  const load = useCallback(async () => {
    try {
      const [list, catalog] = await Promise.all([client.request('connections.list', {}), client.request('models.list', {})]);
      setConnections(list.connections); setModels(catalog.models); setError('');
    } catch (reason) { setError(reason?.message || 'Could not reach the core.'); }
  }, [client]);
  useEffect(() => { if (connected) load(); }, [connected, load]);
  const check = useCallback(async () => {
    setChecking(true);
    try {
      const [result, info] = await Promise.all([
        client.request('connections.test', { connectionId: 'ollama' }),
        client.request('ollama.list', {}).catch(() => null)
      ]);
      recordCheck('ollama', result);
      setStatus(info);
      await load();
    } catch (reason) {
      recordCheck('ollama', null);
      setError(reason?.message || 'Could not check Ollama.');
    } finally { setChecking(false); }
  }, [client, load]);
  const local = connections?.some(item => item.connectionId === 'ollama');
  useEffect(() => { if (connected && local) check(); }, [connected, local, check]);
  const toggle = async ({ connectionId, modelId }, enabled) => {
    await client.request('models.setEnabled', { connectionId, modelId, enabled });
    notifyCatalogChange();
    await load();
  };
  const price = async ({ connectionId, modelId }, inputPerMillion, outputPerMillion) => {
    await client.request('prices.set', { connectionId, modelId, inputPerMillion, outputPerMillion });
    notifyCatalogChange();
    await load();
  };
  const provider = providerCatalog.find(p => p.id === selected);
  const connection = connections?.find(c => c.connectionId === selected);
  const rows = models.filter(model => model.connectionId === selected);
  return <div className="rc models-page">
    <ProviderList connections={connections} tests={tests} selected={selected} onSelect={setSelected} />
    <div className="catalog-content"><div>
      {error && <div role="alert" className="error">{error} <button onClick={connections && local ? check : load}>Retry</button></div>}
      {selected === 'cli' && <CliAgents client={client} connected={connected} />}
      {selected === 'local' && <LocalModels client={client} connected={connected} onChanged={check} />}
      {provider && !error && !connections && <p role="status">Loading providers…</p>}
      {provider && connections && (selected === 'ollama' && connection
        ? <Installed provider={provider} connection={connection} result={tests.ollama} models={rows} status={status}
          checking={checking} check={check} download={() => setSelected('local')} toggle={toggle} />
        : <div key={provider.id} className="provider-side">
          <ProviderDetail provider={provider} connection={connection} test={tests[provider.id]} client={client}
            onChanged={load} onTested={recordCheck} />
          {connection && <ModelsTable models={rows} onToggle={toggle} onPrice={price} />}
        </div>)}
    </div></div>
  </div>;
}
