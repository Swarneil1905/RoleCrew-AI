import { useEffect, useState } from 'react';
import { chatModels, onCheck } from './connection-checks.mjs';

// A provider probe can finish after a picker opens. Only the latest catalog may replace its choices.
export function useChatCatalog(client, connected) {
  const [models, setModels] = useState([]);
  const [connections, setConnections] = useState([]);
  const [catalogError, report] = useState('');
  useEffect(() => {
    if (!connected) return;
    let latest = 0;
    const load = () => {
      const id = ++latest;
      Promise.all([client.request('models.list', {}), client.request('connections.list', {})]).then(([list, providers]) => {
        if (id !== latest) return;
        setConnections(providers.connections);
        setModels(chatModels(list.models));
        report('');
      }, reason => { if (id === latest) report(reason?.message || 'Couldn’t load models.'); });
    };
    const detach = onCheck((_, result) => { if (result?.reachable) load(); });
    load();
    return () => { latest++; detach(); };
  }, [client, connected]);
  return { models, connections, catalogError };
}
