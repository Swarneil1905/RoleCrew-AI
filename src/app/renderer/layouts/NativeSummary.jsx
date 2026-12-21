import React from 'react';
import { Button } from '../../design/components.jsx';
import { useRunHistory } from '../use-run-history.js';
import { nativeMeta, runTitle } from './native-model.mjs';
import { RunMessage } from './RunMessage.jsx';

export function NativeSummary({ run, actions, client, refresh, navigate }) {
  const { history, error, retry } = useRunHistory(run.runId, client);
  const latest = history.rows.findLast(row => row.kind === 'message' && row.actorKind === 'agent' && row.text);
  const open = target => navigate({ type: 'selectTab', ...target });
  return <div className="rc native-summary">
    <div>
      <div>{nativeMeta(run)}</div>
      <h2><button title="Open run" aria-label={'Open run ' + runTitle(run.goal)} onClick={() => open({ tab: 'thread' })}>
        {runTitle(run.goal)}
      </button></h2>
    </div>
    {actions}
    <RunMessage run={run} client={client} refresh={refresh} navigate={navigate} summary={{ history, historyError: error, open }} />
    {error ? <div role="alert">Couldn’t load messages. <Button onClick={retry}>Retry</Button></div>
      : latest ? <div className="native-latest"><strong>{latest.actor}</strong>{' ' + latest.text}</div>
      : <div role="status">{history.lastSeq < run.lastSeq ? 'Loading messages…' : 'No agent has replied.'}</div>}
  </div>;
}
