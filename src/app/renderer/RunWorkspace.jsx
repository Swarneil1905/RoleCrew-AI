import React, { useCallback, useEffect, useReducer, useState } from 'react';
import { Briefing } from './Briefing.jsx';
import { LedgerPanel } from './LedgerPanel.jsx';
import { LedgerTab } from './LedgerTab.jsx';
import { DiffReview } from './DiffReview.jsx';
import { RunInspector } from './RunInspector.jsx';
import { ThreadLog } from './Thread.jsx';
import { Composer } from './Composer.jsx';
import { RunPanel } from './RunPanel.jsx';
import { ThreadHistory } from './thread-model.mjs';
import { Tabs } from './frame/controls.jsx';
import './run-tabs.css';
import { agentNames } from './names.mjs';

// The desktop owns one subscription per run. Serialize registration and release
// for that run when a tab closes and reopens during an outstanding IPC request.
const subscriptions = new Map();
function enqueue(runId, action) {
  const next = (subscriptions.get(runId) || Promise.resolve()).catch(() => {}).then(action);
  subscriptions.set(runId, next);
  next.finally(() => { if (subscriptions.get(runId) === next) subscriptions.delete(runId); }).catch(() => {});
  return next;
}

// One recorded history per open run feeds every sub-tab, so switching tabs never re-reads the journal.
function useRunHistory(runId, client) {
  const [history] = useState(() => new ThreadHistory());
  const [revision, redraw] = useReducer(value => value + 1, 0);
  const [error, setError] = useState('');
  const [attempt, retry] = useReducer(value => value + 1, 0);
  useEffect(() => {
    let active = true, frame = 0, subscription;
    setError('');
    const detach = window.rolecrew.subscribe(batch => {
      if (!active || batch.params.runId !== runId) return;
      history.append(batch.params.events);
      if (!frame) frame = requestAnimationFrame(() => { frame = 0; redraw(); });
    });
    enqueue(runId, async () => {
      if (active) subscription = await client.request('events.subscribe', { runId, afterSeq: history.lastSeq });
    }).catch(reason => { if (active) setError(reason.message || 'Could not open the thread.'); });
    return () => {
      active = false;
      detach();
      cancelAnimationFrame(frame);
      enqueue(runId, async () => { if (subscription) await client.request('events.unsubscribe', subscription); }).catch(() => {});
    };
  }, [runId, client, history, attempt]);
  return { history, revision, error, retry };
}

const fileCount = diffs => new Set([...diffs.values()].flatMap(diff => [...diff.files.keys()])).size;

export function RunWorkspace(props) {
  return props.run ? <Workspace key={props.run.runId} {...props} /> : <p>Select a run to read its thread.</p>;
}

function Workspace({ run, client, refresh, view = { tab: 'thread', split: false, pair: 'diff' }, navigate, ledgerBeside = true, setLedgerBeside,
  connected, native, onNewRun }) {
  const { history, revision, error, retry } = useRunHistory(run.runId, client);
  const [briefing, setBriefing] = useState(null);
  const readArtifact = useCallback(hash => client.request('inspector.blob', { hash }), [client]);
  const select = (tab, target) => navigate?.({ type: 'selectTab', tab, ...target });
  const files = fileCount(history.diffs);
  // The native layout names the same four views for the owner: Conversation, Plan, Changes and Trace.
  const names = native ? ['Conversation', 'Plan', 'Changes', 'Trace'] : ['Thread', 'Ledger', 'Diff', 'Inspector'];
  const items = [{ id: 'thread', label: names[0] }, { id: 'diff', label: files ? `${names[2]} · ${files} ${files === 1 ? 'file' : 'files'}` : names[2] },
    { id: 'ledger', label: names[1] }, { id: 'inspector', label: names[3] }];
  const split = !native && view.split && view.tab !== 'inspector';
  const panes = split ? ['thread', view.tab === 'thread' ? view.pair : view.tab] : [view.tab];
  function pane(tab) {
    if (tab === 'diff') return <DiffReview proposals={history.diffs} revision={revision} focusPath={view.diffPath}
      focusProposal={view.diffProposal} focusSeq={view.diffSeq} onPath={(diffPath, diffProposal) => select(view.tab, { diffPath, diffProposal })}
      runState={run.state} runBranch={run.worktreeBranch} rows={history.rows}
      decide={async params => { await client.request('approvals.decide', params); refresh?.(); }} />;
    if (tab === 'ledger') return <LedgerTab model={history.ledger} revision={history.ledger.revision} goal={run.goal}
      focusSection={view.ledgerSection} />;
    if (tab === 'inspector') return <RunInspector run={run} client={client} focusSeq={view.spanSeq} focusSpan={view.spanId}
      history={history} connected={connected} />;
    if (briefing ?? (run.state === 'completed' && run.crewId === 'crew:analyst-debate')) return <Briefing history={history} revision={revision}
      runId={run.runId} ready={!error && run.state === 'completed' && history.lastSeq >= run.lastSeq} close={() => setBriefing(false)} />;
    const composer = <Composer run={run} client={client} refresh={refresh} onNewRun={onNewRun} />;
    const log = <ThreadLog runId={run.runId} names={agentNames(run)} composer={composer} openBriefing={() => setBriefing(true)}
      history={history} revision={revision} error={error} retry={retry}
      readArtifact={readArtifact} openSpan={spanSeq => select('inspector', { spanSeq })}
      showChanges={({ path, proposalId, beforeSeq }) => select('diff', { diffPath: path, diffProposal: proposalId, diffSeq: beforeSeq })}
      onDecision={async params => { await client.request('approvals.decide', params); await refresh?.(); }} />;
    return split || !ledgerBeside || native ? log
      : <div className="thread-with-ledger">{log}<LedgerPanel model={history.ledger} revision={history.ledger.revision} /></div>;
  }
  // Command output belongs to the run, so the bottom panel keeps it whichever sub-tab is showing.
  return <div className="run-workspace">
    <RunPanel run={run} client={client} history={history} revision={revision} error={error} retry={retry}
      openSpan={spanId => select('inspector', { spanId })} />
    <div className="run-subtabs">
      <Tabs label="Run" items={items} active={view.tab} onSelect={tab => select(tab)} />
      {!native && view.tab === 'thread' && !split && setLedgerBeside && <button className="ledger-toggle" aria-pressed={ledgerBeside}
        onClick={() => setLedgerBeside(!ledgerBeside)}>Show ledger beside thread</button>}
      {!native && <button className="split-toggle" aria-pressed={split} disabled={view.tab === 'inspector'} aria-keyshortcuts="Control+\"
        title="Show Thread beside Diff or Ledger (Ctrl+\)" onClick={() => navigate?.({ type: 'toggleSplit' })}>Split view</button>}
    </div>
    <div className={split ? 'run-panes split' : 'run-panes'}>
      {panes.map((tab, index) => <div key={tab} className="run-pane" id={index === panes.length - 1 ? 'Run-body' : undefined}
        role="tabpanel" aria-label={items.find(item => item.id === tab).label.split(' ·')[0]}>{pane(tab)}</div>)}
    </div>
  </div>;
}
