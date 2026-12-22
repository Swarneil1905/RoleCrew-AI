import React, { useCallback, useEffect, useState } from 'react';
import { NativeSummary } from './layouts/NativeSummary.jsx';
import { Briefing } from './Briefing.jsx';
import { RunStage } from './RunStage.jsx';
import { LedgerTab } from './LedgerTab.jsx';
import { DiffReview } from './DiffReview.jsx';
import { RunInspector } from './RunInspector.jsx';
import { ThreadLog } from './Thread.jsx';
import { Composer } from './Composer.jsx';
import { RunPanelView } from './RunPanel.jsx';
import { RunFrame } from './frame/RunFrame.jsx';
import { useRunHistory } from './use-run-history.js';
import { Tabs } from './frame/controls.jsx';
import './run-tabs.css';
import { agentNames } from './names.mjs';

const fileCount = diffs => new Set([...diffs.values()].flatMap(diff => [...diff.files.keys()])).size;

export function RunWorkspace(props) {
  return props.run ? <Workspace key={props.run.runId} {...props} /> : <p>Select a run to read its thread.</p>;
}

function Workspace({ run, client, refresh, view = { tab: 'thread' }, navigate, connected, native, onNewRun, header, summaryActions, panelTab = 'Trace' }) {
  const { history, revision, error, retry } = useRunHistory(run.runId, client);
  const [briefing, setBriefing] = useState(null);
  const [motion, setMotion] = useState(true);
  const readArtifact = useCallback(hash => client.request('inspector.blob', { hash }), [client]);
  if (summaryActions) return <NativeSummary run={run} client={client} actions={summaryActions} refresh={refresh} navigate={navigate}
    history={history} error={error} retry={retry} />;
  const select = (tab, target) => navigate?.({ type: 'selectTab', tab, ...target });
  const files = fileCount(history.diffs);
  // The native layout names the four views for the owner: Conversation, Plan, Changes and Trace.
  const items = [{ id: 'thread', label: 'Conversation' }, { id: 'diff', label: files ? `Changes · ${files} ${files === 1 ? 'file' : 'files'}` : 'Changes' },
    { id: 'ledger', label: 'Plan' }, { id: 'inspector', label: 'Trace' }];
  const composer = <Composer conversation={!native} run={run} client={client} refresh={refresh} onNewRun={onNewRun} />;
  // Workbench shows the v0.3 conversation; there a briefing is offered once the run has ended, however it ended. Native keeps the log.
  const ended = ['completed', 'failed', 'cancelled'].includes(run.state);
  const openBriefing = native || ended ? () => { setBriefing(true); select('thread'); } : undefined;
  const log = <ThreadLog runId={run.runId} names={agentNames(run)} composer={composer} openBriefing={openBriefing} variant={native ? 'log' : 'conversation'}
    history={history} revision={revision} error={error} retry={retry}
    readArtifact={readArtifact} openSpan={spanSeq => select('inspector', { spanSeq })}
    showChanges={({ path, proposalId, beforeSeq }) => select('diff', { diffPath: path, diffProposal: proposalId, diffSeq: beforeSeq })}
    onDecision={async params => { await client.request('approvals.decide', params); await refresh?.(); }} />;
  const briefingOpen = briefing ?? (run.state === 'completed' && run.crewId === 'crew:analyst-debate');
  const briefingView = () => <Briefing history={history} revision={revision}
    runId={run.runId} ready={!error && run.state === 'completed' && history.lastSeq >= run.lastSeq} close={() => setBriefing(false)} />;
  function pane(tab) {
    if (tab === 'diff') return <DiffReview proposals={history.diffs} revision={revision} focusPath={view.diffPath}
      focusProposal={view.diffProposal} focusSeq={view.diffSeq} onPath={(diffPath, diffProposal) => select(view.tab, { diffPath, diffProposal })}
      runState={run.state} plainFolder={run.plainFolder} accepted={run.endReason === 'accepted'} rows={history.rows}
      decide={async params => { await client.request('approvals.decide', params); refresh?.(); }} />;
    if (tab === 'ledger') return <LedgerTab model={history.ledger} revision={history.ledger.revision} goal={run.goal}
      focusSection={view.ledgerSection} />;
    if (tab === 'inspector') return <RunInspector run={run} client={client} focusSeq={view.spanSeq} focusSpan={view.spanId}
      history={history} connected={connected} />;
    return briefingOpen ? briefingView() : log;
  }
  if (!native) {
    const v3pane = tab => tab === 'thread' ? briefingOpen ? briefingView() :
      <RunStage run={run} history={history} error={error} retry={retry} readArtifact={readArtifact}
        motion={motion} toggleMotion={() => setMotion(value => !value)}
        openSpan={spanSeq => { navigate?.({ type: 'selectPanel', panelTab: 'Trace' }); select('inspector', { spanSeq }); }} />
      : tab === 'inspector' && panelTab !== 'Trace' ? <RunPanelView panel={panelTab} run={run} client={client} history={history} revision={revision}
        error={error} retry={retry} connected={connected} openSpan={spanId => select('inspector', { spanId })} />
      : pane(tab);
    return <RunFrame run={run} header={header} files={files} ledger={history.ledger} tab={view.tab} select={tab => select(tab)} pane={v3pane}
      panel={panelTab} setPanel={value => navigate?.({ type: 'selectPanel', panelTab: value })}
      conversation={log} />;
  }
  return <div className="run-workspace">
    <div className="run-subtabs"><Tabs label="Run" items={items} active={view.tab} onSelect={tab => select(tab)} /></div>
    <div className="run-panes"><div className="run-pane" id="Run-body" role="tabpanel"
      aria-label={items.find(item => item.id === view.tab)?.label.split(' ·')[0]}>{pane(view.tab)}</div></div>
  </div>;
}
