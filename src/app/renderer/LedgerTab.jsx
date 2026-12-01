import React, { memo, useEffect, useRef } from 'react';
import { Icon } from '../design/Icon.js';
import { nextStallAction, spendLabel, stallLabel, stallLimit } from './ledger-model.mjs';
import './ledger-tab.css';

const states = { pending: ['Pending', 'idle'], working: ['Working', 'working'], done: ['Done', 'done'], blocked: ['Blocked', 'blocked'] };
const clock = new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit' });
const time = at => { const value = Date.parse(at); return Number.isFinite(value) ? clock.format(value) : ''; };

function Section({ title, count, children }) {
  // Ids without spaces, so aria-labelledby resolves ("Spend by agent" would otherwise name three missing ids).
  const id = 'ledger-' + title.toLowerCase().replace(/[^a-z0-9]+/g, '-');
  return <section className="ledger-section" aria-labelledby={id}>
    <h2 id={id} tabIndex={-1}>{title}{count != null && <span className="ledger-count">{count}</span>}</h2>{children}</section>;
}

function Goal({ model, goal }) {
  const latest = model.goals.at(-1);
  if (!latest) return <p className="ledger-goal">{goal}</p>;
  const earlier = [goal, ...model.goals.slice(0, -1).map(entry => entry.text)].filter(Boolean);
  return <><p className="ledger-goal">{latest.text}</p>
    <p className="muted">Revised{latest.actor ? ' by ' + latest.actor : ''}{time(latest.at) ? ' at ' + time(latest.at) : ''}.</p>
    {earlier.length > 0 && <details className="ledger-goal-history"><summary>Earlier goals ({earlier.length})</summary>
      <ol>{earlier.map((text, index) => <li key={index}>{text}</li>)}</ol></details>}</>;
}

// Full-width, read-only ledger for one run. The owner changes it only through the thread composer.
export const LedgerTab = memo(function LedgerTab({ model, goal, focusSection }) {
  const tab = useRef(null);
  // The status bar's budget opens the Ledger at its spend section.
  useEffect(() => { if (focusSection) tab.current?.querySelector('#ledger-' + focusSection)?.focus(); }, [focusSection]);
  const stalled = model.stalls >= stallLimit - 1;
  const asks = nextStallAction(model.replans) === 'ask';
  return <article className="ledger-tab" aria-label="Ledger" ref={tab}>
    <Section title="Goal"><Goal model={model} goal={goal} /></Section>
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
        <span>{decision.text}</span><span className="ledger-owner">{decision.actor || 'Author not recorded'}</span>
        <time dateTime={decision.at}>{time(decision.at)}</time></li>)}</ul>
      : <p className="muted">No decisions recorded.</p>}</Section>
    <Section title="Spend by agent">{model.spend.size ? <table className="ledger-spend"><thead><tr><th scope="col">Agent</th>
      <th scope="col">Spend</th><th scope="col">Tokens</th></tr></thead><tbody>{Array.from(model.spend, ([agent, total]) =>
        <tr key={agent}><th scope="row">{agent}</th><td>{spendLabel(total)}</td><td>{total.tokens.toLocaleString()}</td></tr>)}</tbody></table>
      : <p className="muted">No usage recorded.</p>}</Section>
    <Section title="Stall count"><p className={stalled ? 'ledger-stall state-waiting' : 'ledger-stall'}>
      {stalled && <Icon name="waiting" />}<strong>{stallLabel(model.stalls)}</strong>
      <span className="muted"> rounds in a row without progress. {asks
        ? `The lead has already re-planned once; at ${stallLimit} the run asks you.`
        : `At ${stallLimit} the lead re-plans; if it stalls ${stallLimit} more times, the run asks you.`}</span></p></Section>
  </article>;
});
