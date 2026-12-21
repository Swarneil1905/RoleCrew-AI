import React from 'react';
import { Chip, Segmented, Tabs } from '../../design/components.jsx';
import { BudgetMeter } from './controls.jsx';
import { budgetMeter } from '../status-model.mjs';
import { headerMeta, planCount, stateChip, workspaceName } from '../run-header-model.mjs';
import { runTitle } from '../layouts/native-model.mjs';
import './run-frame.css';

// v0.3 run header (RD-05): who and when, the goal, the state, and the run's own actions.
export function RunHeader({ run, actions, onBudget }) {
  const meter = budgetMeter(run);
  const chip = stateChip(run);
  const workspace = workspaceName(run);
  return <div className="run-frame-heading">
    <div className="run-frame-meta">{headerMeta(run)}{workspace && <> · <span className="rc-mono">{workspace}</span></>}
      {meter && !meter.inFooter && <button data-status="budget" onClick={onBudget} aria-label={'Budget ' + meter.label + '. Open Ledger spend'}>
        <BudgetMeter meter={meter} /></button>}</div>
    <div className="run-frame-title"><h1>{runTitle(run.goal)}</h1><Chip tone={chip.tone} dot>{chip.label}</Chip>{actions}</div>
  </div>;
}

const traceViews = [{ value: 'Trace', label: 'Spans' }, { value: 'Checks', label: 'Checks' }, { value: 'Events', label: 'Events' },
  { value: 'Output', label: 'Output' }];

// Crew shows the live stage beside the conversation. Trace holds spans and the former bottom panel.
export function RunFrame({ run, header, files, ledger, tab, select, pane, panel, setPanel, conversation }) {
  const plan = planCount(ledger);
  // Each tab keeps the id its view has had since v0.1 (Run-thread and so on), so links and focus targets still resolve.
  const tabs = [{ id: 'thread', label: 'Crew' }, { id: 'diff', label: 'Changes', count: files || undefined },
    { id: 'ledger', label: 'Plan', count: plan ?? undefined }, { id: 'inspector', label: 'Trace' }]
    .map(item => ({ ...item, domId: 'Run-' + item.id, panel: 'Run-body' }));
  const spoken = { diff: files === 1 ? 'Changes, 1 file' : `Changes, ${files} files`, ledger: `Plan, ${plan} done` };
  const current = tabs.find(item => item.id === tab) || tabs[0];
  return <div className="run-frame">
    <section className="run-frame-center" aria-label={'Run · ' + runTitle(run.goal)}>
      <div className="run-frame-head">{header}<Tabs label="Run views" value={current.id} onChange={select}
        tabs={tabs.map(item => item.count == null ? item : { ...item, ariaLabel: spoken[item.id] })} /></div>
      <div className="run-frame-body" id="Run-body" role="tabpanel" aria-labelledby={current.domId}>
        {current.id === 'inspector' && <div className="run-frame-trace-views">
          <Segmented size="sm" label="Trace view" value={panel} onChange={setPanel} options={traceViews} /></div>}
        {current.id === 'inspector' && panel !== 'Trace' ? <div className="run-frame-trace-panel">{pane(current.id)}</div> : pane(current.id)}
      </div>
    </section>
    <aside className="run-frame-conversation" aria-label="Conversation" data-focus-region tabIndex={-1}>{conversation}</aside>
  </div>;
}
