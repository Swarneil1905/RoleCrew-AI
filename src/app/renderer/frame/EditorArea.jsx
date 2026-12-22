import React, { useEffect, useLayoutEffect, useRef } from 'react';
import { Icon } from '../../design/Icon.js';
import { RunControls, RunPreview } from '../run-forms.jsx';
import { NewRun } from '../newrun/NewRun.jsx';
import { Models } from '../models/Models.jsx';
import { CrewSetup } from '../CrewSetup.jsx';
import { ReviewInbox } from '../ReviewInbox.jsx';
import { AgentsScreen } from '../AgentsScreen.jsx';
import { Settings } from '../settings/Settings.jsx';
import { Home } from '../home/Home.jsx';
import { Status } from './controls.jsx';
import { RunEnding } from '../RunEnding.jsx';
import { agentState } from '../sidebar-model.mjs';
import { RunMessage } from '../layouts/RunMessage.jsx';
import { ReconcileBanner } from '../ReconcileBanner.jsx';
import { nativeMeta, runTitle } from '../layouts/native-model.mjs';
import { RunHeader } from './RunFrame.jsx';

const sectionNames = { home: 'Home', settings: 'Settings', connections: 'Models', crews: 'Crew setup', review: 'Review', agents: 'Agents' };

// A run participant chosen from the palette that is not a saved agent: shown by name in the run itself, in both layouts.
function Participant({ run, target, close }) {
  const card = useRef(null);
  const agent = run.agents?.find(item => item.agentId === target.agentId);
  const state = agentState(agent?.state);
  useEffect(() => { if (!document.querySelector('dialog[open]')) card.current?.focus(); }, [target]);
  return <section className="run-participant" data-agent-id={target.agentId}
    ref={card} tabIndex={-1} aria-label={'Participant · ' + (agent?.name || target.agentId)}>
    <strong>{agent?.name || target.agentId}</strong>
    <span className="muted">Took part in this run{agent?.runtime && agent.runtime !== 'unknown' ? ' · ' + agent.runtime : ''}
      {agent?.kind ? ' · ' + agent.kind : ''}. Not a saved agent.</span>
    {agent && <span className={'crew-state state-' + state.icon}><Icon name={state.icon} />{state.label}</span>}
    <button aria-label={'Close participant ' + (agent?.name || target.agentId)} onClick={close}>Close</button>
  </section>;
}

function RunContent({ native, compact, active, client, run, renderThread, refresh, loading, runView, navigateRun,
  agentTarget, clearAgentTarget, connected, onNewRun, actions, panelTab }) {
  if (active === 'welcome') return <div className="detail-content"><h2>Run detail</h2><p>Select a run to see its thread and ledger.</p></div>;
  if (!run && loading) return <div className="detail-content" role="status">Loading run…</div>;
  if (!run) return <div className="detail-content"><h1>Run unavailable</h1><p>Refresh the run list to try again.</p>
    <button onClick={refresh}>Refresh runs</button></div>;
  // Keep the workspace mounted so expanding a summary keeps the same history subscription.
  return <div className={compact ? undefined : 'run-detail'}>
    {native && !compact && <div className="run-heading"><div><div className="eyebrow">{nativeMeta(run)}</div>
      <h1>{runTitle(run.goal)}</h1><Status run={run} /></div>{actions}</div>}
    {!compact && agentTarget?.runId === run.runId && <Participant run={run} target={agentTarget} close={clearAgentTarget} />}
    {!compact && <ReconcileBanner run={run} client={client} refresh={refresh} navigate={navigateRun} />}
    {native && !compact && <RunMessage key={run.runId} run={run} client={client} refresh={refresh} navigate={navigateRun} />}
    {!renderThread && <RunPreview key={run.runId} run={run} client={client} refresh={refresh} />}
    {renderThread ? renderThread({ run, client, refresh, summaryActions: compact && actions, view: runView, navigate: navigateRun, panelTab,
      connected, native, onNewRun, header: native ? null : <RunHeader run={run} actions={actions}
        onBudget={() => navigateRun({ type: 'selectTab', tab: 'ledger', ledgerSection: 'spend-by-agent' })} /> })
      : <div className="detail-content"><h2>Run details</h2>
      <dl><dt>Crew</dt><dd>{run.crewId}</dd><dt>Recorded events</dt><dd>{run.lastSeq}</dd></dl></div>}
  </div>;
}

// Open approval goes to the thread (Workbench) or the run detail (Native) and focuses the approval's first usable button.
// The thread and the approval preview load after the click, so it looks again for up to a second.
export function openApproval(run, native, openRunAt) {
  openRunAt(run.runId, { tab: 'thread' });
  const target = native && !run.replyIssue ? '.analyst-message[role=status] button:not(:disabled)' : '.approval-card.awaiting button:not(:disabled)';
  let tries = 60;
  const focus = () => { const button = document.querySelector(target); if (button) button.focus(); else if (--tries) requestAnimationFrame(focus); };
  requestAnimationFrame(focus);
}

export function EditorArea({ regions, section, active, crewOpened, run, client, refresh, renderRunControls, appearance, ...props }) {
  const { native, runList, compact } = regions;
  // Move focus in the same commit that opens the list. A later frame can steal focus from the next keystroke.
  const focusFilter = useRef(false);
  useLayoutEffect(() => {
    if (!focusFilter.current) return;
    focusFilter.current = false;
    document.querySelector('.runs-list input')?.focus();
  });
  const homeProps = { client, connected: props.connected, runs: props.runs || [], onNewRun: props.onNewRun,
    openRun: item => props.openRunAt(item.runId, { tab: 'thread' }), openModels: () => props.navigateRun({ type: 'setSection', section: 'connections' }) };
  const showDraft = active === 'new';
  // The run header belongs to a run: a Workbench run tab, or the run open on the Native Runs page (UI-39).
  const runView = section === 'runs' && !showDraft && active !== 'welcome';
  // v0.3 Workbench (RD-05) has no Open approval: the approval card is always in the conversation beside the run.
  const controls = run && runView && { run, client, refresh, confirmStop: appearance.settings.confirmStop,
    onApproval: () => openApproval(run, native, props.openRunAt), omit: native && !compact ? [] : ['approval'], spend: !!native && !compact };
  // QA-12: Workbench keeps its run actions in the bar over the run tab; Native puts them in the run detail header.
  const actions = controls && <div key={run.runId}>{renderRunControls ? renderRunControls(controls) : <RunControls {...controls} />}</div>;
  return <>
    {run && runView && <RunEnding key={run.runId} run={run} client={client} refresh={refresh} onNewRun={props.onNewRun} />}
    {native && props.error && <div className="analyst-message" role="alert"><Icon name="failed" />
      <span>Couldn’t refresh runs.
        {' ' + String(props.error).replace(/^Error invoking remote method '[^']*': (Error: )?/, '')}</span><button onClick={refresh}>Retry</button></div>}
      <main className={runList ? 'editor-main analyst-split' : 'editor-main'} data-summary={compact || undefined}
        data-focus-region={native ? undefined : true} tabIndex={-1}>
        {runList}
        <section id="Editor-body" role="region" aria-label={section !== 'runs' ? sectionNames[section] || section
          : active === 'welcome' ? 'Home' : active === 'new' ? 'New run' : 'Run detail'}
            data-focus-region={native || undefined} tabIndex={native ? -1 : undefined}>
          {section === 'home' && native && <Home {...homeProps} />}
          {section === 'settings' && <Settings {...appearance} />}
          {section === 'connections' && <Models client={client} connected={props.connected} />}
          {section === 'review' && <ReviewInbox client={client} runs={props.runs || []} version={props.inboxVersion} openRun={props.openRunAt}
            refresh={refresh} />}
          {section === 'agents' && <AgentsScreen client={client} runs={props.runs || []} refresh={refresh} onNewRun={props.onNewRun}
            openRun={(item, tab) => props.openRunAt(item.runId, { tab })} />}
          {!native && (section === 'home' || (section === 'runs' && active === 'welcome')) &&
            <NewRun key={section} {...homeProps} surface="home" onCreated={props.onCreated} openCrew={props.openCrew}
              viewAll={() => {
                focusFilter.current = true;
                props.showList();
                appearance.updateLayout({ sidebarOpen: true });
                props.navigateRun({ type: 'welcome' });
              }}
              defaultWorkspace={appearance.settings.defaultWorkspace} askCloud={appearance.settings.askCloud}
              modelApproval={appearance.settings.modelApproval}
              runBudget={appearance.settings.runBudget} inboxVersion={props.inboxVersion} />}
          {runView || (native && section === 'runs' && active === 'welcome')
            ? <RunContent {...props} native={native} compact={compact} run={run} active={active} client={client} refresh={refresh}
              actions={actions} /> : null}
          {crewOpened && <div hidden={section !== 'crews'}><CrewSetup client={client} connected={props.connected} target={props.crewTarget}
            defaults={appearance.settings} onUseInRun={props.onNewRun}
            onSetUp={() => props.navigateRun?.({ type: 'setSection', section: 'connections' })} /></div>}
          {/* Last, so a kept draft's heading never comes before the open section's. */}
          {(showDraft || props.draftOpen) && <div hidden={section !== 'runs' || !showDraft}>
            <NewRun surface={native ? 'native' : 'form'} client={client} connected={props.connected} onCreated={props.onCreated}
            initialCrew={props.draftCrew} seed={props.draft} visible={section === 'runs' && showDraft}
            defaultWorkspace={appearance.settings.defaultWorkspace} askCloud={appearance.settings.askCloud}
              modelApproval={appearance.settings.modelApproval} runBudget={appearance.settings.runBudget}
            openModels={homeProps.openModels} openCrew={props.openCrew} /></div>}
        </section>
      </main>
  </>;
}
