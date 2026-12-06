import React, { useEffect, useRef } from 'react';
import { Icon } from '../../design/Icon.js';
import { NewRun, RunControls, RunPreview } from '../run-forms.jsx';
import { Models } from '../models/Models.jsx';
import { OutputHost } from '../AgentOutput.jsx';
import { CrewSetup } from '../CrewSetup.jsx';
import { ReviewInbox } from '../ReviewInbox.jsx';
import { AgentsView } from '../AgentsView.jsx';
import { Settings } from '../settings/Settings.jsx';
import { Status } from './controls.jsx';
import { agentState } from '../sidebar-model.mjs';

function RunNotice({ state }) {
  if (state === 'awaiting_approval') return <div className="analyst-message" role="status">
    <Icon name="waiting" />Waiting for you. Review the request in the thread.</div>;
  if (state === 'failed' || state === 'needs_reconciliation') return <div className="analyst-message" role="alert">
    <Icon name="failed" />{state === 'failed' ? 'This run failed.' : 'This run needs reconciliation.'} Review its recorded events.</div>;
  return null;
}
// A run participant chosen from the palette that is not a saved agent: shown by name in the run itself, in both layouts.
function Participant({ run, target, close }) {
  const card = useRef(null);
  const agent = run.agents?.find(item => item.agentId === target.agentId);
  const state = agentState(agent?.state);
  useEffect(() => { if (!document.querySelector('dialog[open]')) card.current?.focus(); }, [target]);
  return <section className="run-participant" ref={card} tabIndex={-1} aria-label={'Participant · ' + (agent?.name || target.agentId)}>
    <strong>{agent?.name || target.agentId}</strong>
    <span className="muted">Took part in this run{agent?.runtime && agent.runtime !== 'unknown' ? ' · ' + agent.runtime : ''}
      {agent?.kind ? ' · ' + agent.kind : ''}. Not a saved agent.</span>
    {agent && <span className={'crew-state state-' + state.icon}><Icon name={state.icon} />{state.label}</span>}
    <button aria-label={'Close participant ' + (agent?.name || target.agentId)} onClick={close}>Close</button>
  </section>;
}

function RunContent({ native, active, client, run, renderThread, refresh, loading, runView, navigateRun,
  ledgerBeside, setLedgerBeside, agentTarget, clearAgentTarget, connected }) {
  if (active === 'welcome') return <div className="detail-content"><h2>Run detail</h2><p>Select a run to see its thread and ledger.</p></div>;
  if (!run && loading) return <div className="detail-content" role="status">Loading run…</div>;
  if (!run) return <div className="detail-content"><h1>Run unavailable</h1><p>Refresh the run list to try again.</p>
    <button onClick={refresh}>Refresh runs</button></div>;
  return <div className="run-detail">
    <div className="run-heading"><div><div className="eyebrow">RUN · {run.runId}</div><h1>{run.goal}</h1><Status state={run.state} /></div></div>
    {agentTarget?.runId === run.runId && <Participant run={run} target={agentTarget} close={clearAgentTarget} />}
    {native && <RunNotice state={run.state} />}
    {!renderThread && <RunPreview key={run.runId} run={run} client={client} refresh={refresh} />}
    {renderThread ? renderThread({ run, client, refresh, view: runView, navigate: navigateRun,
      ledgerBeside, setLedgerBeside, connected }) : <div className="detail-content"><h2>Run details</h2>
      <dl><dt>Crew</dt><dd>{run.crewId}</dd><dt>Recorded events</dt><dd>{run.lastSeq}</dd></dl></div>}
  </div>;
}

export function EditorArea({ regions, section, active, crewOpened, run, client, refresh, renderRunControls, outputHost, appearance, ...props }) {
  const { native, commands, runList, editorTabs } = regions;
  const showDraft = active === 'welcome' && (!native || props.creating);
  return <>
    {editorTabs}
    <div className="run-toolbar" aria-label={native ? 'Command bar' : 'Run controls'} role="region" data-focus-region={native || undefined}>
      {commands}
      <span className="run-toolbar-context">{run ? <><span className="run-toolbar-goal" title={run.goal}>{run.goal}</span><Status state={run.state} /></>
        : 'Select a run to control it'}</span>
      <div key={run?.runId || 'no-run'}>{run && renderRunControls ? renderRunControls({ run, client, refresh, confirmStop: appearance.settings.confirmStop })
        : <RunControls run={run} client={client} refresh={refresh} confirmStop={appearance.settings.confirmStop} />}</div>
    </div>
    {native && props.error && <div className="analyst-message" role="alert"><Icon name="failed" />
      <span>Couldn’t refresh runs. {props.error}</span><button onClick={refresh}>Retry</button></div>}
    <OutputHost.Provider value={outputHost}>
      <main className={native && section === 'runs' ? 'editor-main analyst-split' : 'editor-main'}
        data-focus-region={native ? undefined : true} tabIndex={-1}>
        {runList}
        <section id="Editor-body" role={native ? 'region' : 'tabpanel'} aria-label={native ? (section === 'runs' ? 'Run detail' : section) : undefined}
          aria-labelledby={native ? undefined : `Editor-${section === 'runs' ? active : section}`}
            data-focus-region={native || undefined} tabIndex={native ? -1 : undefined}>
          {section === 'settings' && <Settings {...appearance} />}
          {section === 'connections' && <Models client={client} connected={props.connected} />}
          {section === 'review' && <ReviewInbox client={client} runs={props.runs || []} version={props.inboxVersion} openRun={props.openRunAt}
            refresh={refresh} />}
          {section === 'agents' && <AgentsView client={client} />}
          {section === 'runs' && !showDraft && <RunContent {...props} native={native} run={run} active={active} client={client} refresh={refresh} />}
          {showDraft && <div hidden={section !== 'runs'}><NewRun client={client} connected={props.connected} onCreated={props.onCreated}
            defaultWorkspace={appearance.settings.defaultWorkspace} /></div>}
          {crewOpened && <div hidden={section !== 'crews'}><CrewSetup client={client} connected={props.connected} target={props.crewTarget}
            onSetUp={() => props.navigateRun?.({ type: 'setSection', section: 'connections' })} /></div>}
        </section>
      </main>
    </OutputHost.Provider>
  </>;
}
