import React, {memo} from 'react';
import {Icon} from '../design/Icon.js';
import {spendLabel, stallLabel} from './ledger-model.mjs';
import './ledger-panel.css';

const states = {pending:'Not started', working:'Working', done:'Done', blocked:'Blocked'};
function Notes({title, items, empty}) {
  return <section><h3>{title}</h3>{items.length
    ? <ul>{items.map((text, i) => <li key={i}>{text}</li>)}</ul> : <p className="muted">{empty}</p>}</section>;
}

export const LedgerPanel = memo(function LedgerPanel({model}) {
  return <details open className="run-ledger">
    <summary>Ledger</summary>
    <div className="ledger-body">
      <section><h3>Plan<small className="ledger-stalls">Stalls {stallLabel(model.stalls)}</small></h3>{model.plan.length ? <ol className="ledger-plan">
        {model.plan.map(step => {
          const state = states[model.statuses.get(step.id)] || 'Not started';
          return <li key={step.id}><Icon name={state === 'Not started' ? 'idle' : state.toLowerCase()} />
            <div>{step.text}<small>{step.owner || 'Unassigned'} · {state}</small></div></li>;
        })}
      </ol> : <p className="muted">No steps recorded.</p>}</section>
      <Notes title="Facts" items={model.facts} empty="No facts recorded." />
      <Notes title="Decisions" items={model.decisionRecords.map(d => d.actor ? d.text + ' · ' + d.actor : d.text)} empty="No decisions recorded." />
      <section><h3>Spend by agent</h3>{model.spend.size ? <dl>{Array.from(model.spend, ([agent, total]) =>
        <React.Fragment key={agent}><dt>{agent}</dt><dd>{spendLabel(total)}<small>{total.tokens.toLocaleString()} tokens</small></dd></React.Fragment>)}</dl>
        : <p className="muted">No usage recorded.</p>}</section>
    </div>
  </details>;
});
