import React from 'react';
import { Icon } from '../../design/Icon.js';
import { NewRun, RunControls, RunPreview, Connections } from '../run-forms.jsx';
import { OutputHost } from '../AgentOutput.jsx';
import { CrewSetup } from '../CrewSetup.jsx';
import { AppearanceSettings } from '../AppearanceSettings.jsx';
import { Status } from './controls.jsx';

function RunNotice({ state }) {
  if (state === 'awaiting_approval') return <div className="analyst-message" role="status">
    <Icon name="waiting" />Waiting for you. Review the request in the thread.</div>;
  if (state === 'failed' || state === 'needs_reconciliation') return <div className="analyst-message" role="alert">
    <Icon name="failed" />{state === 'failed' ? 'This run failed.' : 'This run needs reconciliation.'} Review its recorded events.</div>;
  return null;
}
function RunContent({ native, active, client, run, renderThread, refresh, loading, runView, navigateRun,
  ledgerBeside, setLedgerBeside }) {
  if (active === 'welcome') return <div className="detail-content"><h2>Run detail</h2><p>Select a run to see its thread and ledger.</p></div>;
  if (!run && loading) return <div className="detail-content" role="status">Loading run…</div>;
  if (!run) return <div className="detail-content"><h1>Run unavailable</h1><p>Refresh the run list to try again.</p>
    <button onClick={refresh}>Refresh runs</button></div>;
  return <div className="run-detail">
    <div className="run-heading"><div><div className="eyebrow">RUN · {run.runId}</div><h1>{run.goal}</h1><Status state={run.state} /></div></div>
    {native && <RunNotice state={run.state} />}
    {!renderThread && <RunPreview key={run.runId} run={run} client={client} refresh={refresh} />}
    {renderThread ? renderThread({ run, client, refresh, view: runView, navigate: navigateRun,
      ledgerBeside, setLedgerBeside }) : <div className="detail-content"><h2>Run details</h2>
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
      <div key={run?.runId || 'no-run'}>{run && renderRunControls ? renderRunControls({ run, client, refresh })
        : <RunControls run={run} client={client} refresh={refresh} />}</div>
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
          {section === 'settings' && <AppearanceSettings {...appearance} />}
          {section === 'connections' && <Connections client={client} />}
          {section === 'runs' && !showDraft && <RunContent {...props} native={native} run={run} active={active} client={client} refresh={refresh} />}
          {showDraft && <div hidden={section !== 'runs'}><NewRun client={client} connected={props.connected} onCreated={props.onCreated} /></div>}
          {crewOpened && <div hidden={section !== 'crews'}><CrewSetup client={client} connected={props.connected} target={props.crewTarget} /></div>}
        </section>
      </main>
    </OutputHost.Provider>
  </>;
}
