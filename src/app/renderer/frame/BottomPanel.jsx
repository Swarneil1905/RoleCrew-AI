import React from 'react';
import { Icon } from '../../design/Icon.js';
import { ResizeHandle, Tabs } from './controls.jsx';

const panels = ['Trace', 'Checks', 'Events', 'Output'].map(id => ({ id, label: id }));

function PanelContent({ panel, connected, loading, error, section, run, refresh, setOutputHost, openInspector }) {
  if (panel === 'Output') return <div ref={setOutputHost}>{!run || section !== 'runs' ? <p>Open a run to see its command output.</p> : null}</div>;
  if (panel === 'Events') return <>
    <p>{run ? `${run.lastSeq} recorded events for this run.` : 'Select a run to inspect its recorded activity.'}</p>
    <p className="muted">Messages and approvals appear in the run Thread.</p>
  </>;
  if (panel === 'Checks') return <>
    <span className={connected ? 'state-done' : 'state-waiting'}><Icon name={connected ? 'done' : 'waiting'} />
      {' '}{connected ? 'Core connected' : loading ? 'Connecting to core…' : 'Core needs attention'}</span>
    <p className="muted">{connected ? 'Run history is available from the local core.' : error || 'Waiting for the local core.'}</p>
    {!connected && <button onClick={refresh}>Retry connection</button>}
  </>;
  // The full Inspector is a run sub-tab; this strip only points to it.
  return run && section === 'runs' ? <>
    <p>Spans, timings, tokens and cost for this run are in its Inspector tab.</p>
    <button onClick={openInspector}>Open Inspector</button>
  </> : <p>Select a run to inspect its trace.</p>;
}

export function BottomPanel({ panel, setPanel, layout, updateLayout, height, ...props }) {
  if (!layout.panelOpen) return null;
  function collapse() {
    updateLayout({ panelOpen: false });
    document.querySelector('.editor-main')?.focus();
  }
  return <>
    <ResizeHandle direction="horizontal" value={layout.panelHeight} min={120} max={Math.max(120, height / 2)}
      onChange={panelHeight => updateLayout({ panelHeight })} />
    <section className="bottom-panel" aria-label="Bottom panel" data-focus-region style={{ height: layout.panelHeight }}>
      <div className="panel-header">
        <Tabs label="Panel" items={panels} active={panel} onSelect={setPanel} />
        <button aria-label="Collapse bottom panel" onClick={collapse}>×</button>
      </div>
      <div id="Panel-body" role="tabpanel" aria-labelledby={`Panel-${panel}`} className="panel-body"><PanelContent panel={panel} {...props} /></div>
    </section>
  </>;
}
