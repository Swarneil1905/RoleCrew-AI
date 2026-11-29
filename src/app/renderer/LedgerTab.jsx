import React, { memo } from 'react';
import { Icon } from '../design/Icon.js';
import { spendLabel, stallLabel, stallLimit } from './ledger-model.mjs';
import './ledger-tab.css';

const states = { pending: ['Pending', 'idle'], working: ['Working', 'working'], done: ['Done', 'done'], blocked: ['Blocked', 'blocked'] };
const clock = new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit' });
const time = at => { const value = Date.parse(at); return Number.isFinite(value) ? clock.format(value) : ''; };

function Section({ title, count, children }) {
  return <section className="ledger-section" aria-labelledby={'ledger-' + title}>
    <h2 id={'ledger-' + title}>{title}{count != null && <span className="ledger-count">{count}</span>}</h2>{children}</section>;
}

// Full-width, read-only ledger for one run. The owner changes it only through the thread composer.
export const LedgerTab = memo(function LedgerTab({ model, goal }) {
  const stalled = model.stalls >= stallLimit - 1;
  return <article className="ledger-tab" aria-label="Ledger">
    <Section title="Goal"><p className="ledger-goal">{goal}</p></Section>
    <Section title="Plan" count={model.plan.length}>{model.plan.length ? <ol className="ledger-steps">{model.plan.map((step, index) => {
      const [label, icon] = states[model.statuses.get(step.id)] || states.pending;
      return <li key={step.id}><span className="ledger-step-no">{index + 1}</span><span className="ledger-step-text">{step.text}</span>
        <span className="ledger-owner">{step.owner || 'Unassigned'}</span>
        <span className={'ledger-state state-' + icon}><Icon name={icon} />{label}</span></li>;
    })}</ol> : <p className="muted">No plan yet. The main agent posts one when it starts.</p>}</Section>
    <Section title="Facts" count={model.facts.length}>{model.facts.length
      ? <ul className="ledger-notes">{model.facts.map((fact, index) => <li key={index}>{fact}</li>)}</ul>
      : <p className="muted">No facts recorded.</p>}</Section>
    <Section title="Decisions" count={model.decisionRecords.length}>{model.decisionRecords.length
      ? <ul className="ledger-decisions">{model.decisionRecords.map((decision, index) => <li key={index}>
        <span>{decision.text}</span><span className="ledger-owner">{decision.actor || 'Unknown agent'}</span>
        <time dateTime={decision.at}>{time(decision.at)}</time></li>)}</ul>
      : <p className="muted">No decisions recorded.</p>}</Section>
    <Section title="Spend by agent">{model.spend.size ? <table className="ledger-spend"><thead><tr><th scope="col">Agent</th>
      <th scope="col">Spend</th><th scope="col">Tokens</th></tr></thead><tbody>{Array.from(model.spend, ([agent, total]) =>
        <tr key={agent}><th scope="row">{agent}</th><td>{spendLabel(total)}</td><td>{total.tokens.toLocaleString()}</td></tr>)}</tbody></table>
      : <p className="muted">No usage recorded.</p>}</Section>
    <Section title="Stall count"><p className={stalled ? 'ledger-stall state-waiting' : 'ledger-stall'}>
      {stalled && <Icon name="waiting" />}<strong>{stallLabel(model.stalls)}</strong>
      <span className="muted"> consecutive steps without progress. The run stops for you at {stallLimit}.</span></p></Section>
  </article>;
});
