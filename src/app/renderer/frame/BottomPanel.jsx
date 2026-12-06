import React from 'react';
import { Icon } from '../../design/Icon.js';
import { ResizeHandle, Tabs } from './controls.jsx';

const panels = ['Trace', 'Checks', 'Events', 'Output'].map(id => ({ id, label: id }));

const empty = { Trace: 'Select a run to see its latest spans.', Events: 'Select a run to list its recorded events.',
  Output: 'Open a run to see its command output.' };

// With a run open, the run renders each tab into this host from its own recorded history (RunPanel).
function PanelContent({ panel, connected, loading, error, section, run, refresh, setOutputHost }) {
  const open = run && section === 'runs';
  return <><div ref={setOutputHost} className="panel-host" hidden={!open} />
    {!open && (panel === 'Checks' ? <>
      <span className={connected ? 'state-done' : 'state-waiting'}><Icon name={connected ? 'done' : 'waiting'} />
        {' '}{connected ? 'Core connected' : loading ? 'Connecting to core…' : 'Core needs attention'}</span>
      <p className="muted">{connected ? 'Open a run to see its checks.' : error || 'Waiting for the local core.'}</p>
      {!connected && <button onClick={refresh}>Retry connection</button>}
    </> : <p className="muted">{empty[panel]}</p>)}</>;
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
      <div id="Panel-body" role="tabpanel" tabIndex={0} aria-labelledby={`Panel-${panel}`}
        className="panel-body"><PanelContent panel={panel} {...props} /></div>
    </section>
  </>;
}
