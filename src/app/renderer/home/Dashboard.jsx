import React, { useEffect, useState } from 'react';
import { AgentTile, Card, Chip, CheckMark } from '../../design/components.jsx';
import { ageSince } from '../sidebar-model.mjs';
import { runStateOf } from '../run-end-model.mjs';
import { recentRuns } from './home-model.mjs';
import { tile, weekly } from '../newrun/launch-model.mjs';
import { useNow } from '../use-now.js';

function Metric({ label, value, note, tone }) {
  return <Card><div className="rc-label">{label}</div>
    <div data-tone={tone || ''}><strong>{value}</strong><small>{note}</small></div></Card>;
}

function Computer({ client, connected, catalog, openModels }) {
  const [checks, setChecks] = useState(null);
  const [error, setError] = useState('');
  const [retry, refresh] = useState(0);
  useEffect(() => {
    if (!connected) return;
    let live = true;
    setError('');
    client.request('system.checks', {}).then(result => { if (live) setChecks(result.checks); },
      reason => { if (live) setError(reason.message); });
    return () => { live = false; };
  }, [client, connected, retry]);
  const core = name => ['Ollama', 'Git'].includes(name);
  const optional = checks?.filter(row => !core(row.name) && row.status !== 'found');
  const ready = checks?.filter(row => core(row.name) && row.status === 'found').length === 2;
  const count = catalog.filter(model => model.connectionId === 'ollama').length;
  function detail(row) {
    if (row.status !== 'found') return row.status === 'needs_sign_in' ? 'Sign in' : 'Not found';
    if (row.name === 'Ollama') return count + (count === 1 ? ' model' : ' models');
    if (row.name === 'Git') return row.detail?.match(/\d+\.\d+/)?.[0] || 'Ready';
    return row.name === 'Gemini CLI' ? 'Installed' : 'signed in';
  }
  return <Card className="launch-computer">
    <header><h2>This computer</h2>
      {checks && connected && !error && <Chip tone={ready ? 'success' : 'waiting'}>{ready ? 'Ready' : 'Check setup'}</Chip>}</header>
    {!connected ? <p role="status">Waiting for the local core…</p> : error ? <p role="alert">{error}
      <button type="button" onClick={() => refresh(retry + 1)}>Retry</button></p>
      : !checks ? <p role="status">Checking this computer…</p> : <>
        {checks.filter(row => !optional.includes(row)).map(row =>
          <div key={row.name} title={row.fix || row.detail}>
            {row.status === 'found' ? <CheckMark width={2.5} /> : <i />}
            <span>{row.name}</span><span>{detail(row)}</span>
          </div>)}
        {!!optional.length && <div><i /><span>{optional.map(row => row.name).join(', ')}</span>
          <button type="button" className="launch-link" onClick={openModels}>Optional</button></div>}
        {!ready && <button type="button" onClick={openModels}>Open Models</button>}
      </>}
  </Card>;
}

function Recent({ runs, openRun, viewAll, now }) {
  return <Card className="launch-recent">
    <header><h2>Recent runs</h2><button type="button" className="launch-link" onClick={viewAll}>View all</button></header>
    {!runs.length && <p>No runs yet. Enter a goal to start one.</p>}
    {recentRuns(runs, 3).map(run => {
      const { icon, label } = runStateOf(run);
      const state = run.pendingApprovals ? 'Needs you' : run.state === 'running' ? 'Working'
        : icon === 'done' ? label + ' · ' + ageSince(run.updatedAt, now) : label;
      const order = agent => agent.writes ? 0 : tile(agent.name) === 'skeptic' ? 2 : 1;
      const agents = [...(run.agents || [])].sort((a, b) => order(a) - order(b));
      return <button type="button" key={run.runId} data-icon={run.state === 'running' && !run.pendingApprovals ? 'running' : icon} onClick={() => openRun(run)}>
        <i /><span>{run.goal.split('\n')[0]}</span>
        <span className="launch-tiles">{agents.slice(0, 4).map(a => <AgentTile key={a.agentId || a.name} role={tile(a.name)} size={22} />)}</span>
        <small>{state}</small>
      </button>;
    })}
  </Card>;
}

export function Dashboard(props) {
  const { runs, client, connected, inboxVersion } = props;
  const [approval, setApproval] = useState(null);
  const now = useNow(60000, true);
  const waiting = runs.reduce((n, run) => n + (run.pendingApprovals || 0), 0);
  useEffect(() => {
    setApproval(null);
    if (!connected || waiting !== 1) return;
    let live = true;
    client.request('approvals.list', {}).then(({ approvals }) => { if (live) setApproval(approvals[0]?.kind); }, () => {});
    return () => { live = false; };
  }, [client, connected, waiting, inboxVersion]);
  if (!connected) return <div className="launch-overview">
    <Card className="launch-recent"><header><h2>Recent runs</h2>
      <button type="button" className="launch-link" onClick={props.viewAll}>View all</button></header>
      <p role="status">Waiting for run history…</p></Card>
    <Computer {...props} />
  </div>;
  const { count, delta, spend } = weekly(runs, now);
  const note = waiting === 1 ? approval === 'write' ? 'file edit to approve' : 'approval' : 'approvals';
  return <>
    <div className="launch-stats">
      <Metric label="Waiting for you" value={waiting} note={note} tone={waiting ? 'waiting' : ''} />
      <Metric label="Runs this week" value={count} tone={delta > 0 ? 'up' : ''}
        note={delta ? (delta > 0 ? '↑ ' : '↓ ') + Math.abs(delta) + ' vs last week' : 'same as last week'} />
      <Metric label="Spent this week" value={spend} note={spend === 'Unknown' ? 'cost not reported' : 'recorded spend'} />
    </div>
    <div className="launch-overview"><Recent {...props} now={now} /><Computer {...props} /></div>
  </>;
}
