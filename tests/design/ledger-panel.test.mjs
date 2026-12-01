import test from 'node:test';
import assert from 'node:assert/strict';
import { ThreadHistory } from '../../src/app/renderer/thread-model.mjs';
import { spendLabel, stallLabel, summarySpendLabel } from '../../src/app/renderer/ledger-model.mjs';
import { clampLayout, ledgerBeside } from '../../src/app/renderer/workbench-state.js';

test('ledger replays plan ownership, progress, decisions and precise spend from the run stream', () => {
  const history = new ThreadHistory();
  let seq = 0;
  const event = (type, payload, id = 'lead') => ({seq: ++seq, type, payload, actor:{kind:'agent', id}});
  const ledger = (section, op, value) => event('rolecrew.ledger.updated', {section, op, value});
  const bill = (id, usd) => event('rolecrew.usage.recorded', {turnId:'t', tokensIn:4, tokensOut:2, usd, priceStatus:usd === null ? 'unknown' : 'known'}, id);
  const entries = [
    ledger('plan','set',JSON.stringify({id:'a',text:'Trace receipts',owner:'analyst'})),
    ledger('plan','append',JSON.stringify({id:'b',text:'Review findings'})),
    ledger('facts','append','CSV source'), ledger('decisions','append','Draft'), ledger('decisions','remove','Draft'),
    ledger('decisions','append','Use net sales'),
    ledger('progress','set',JSON.stringify({steps:[{id:'a',status:'working'}],stallCount:2,replans:0})),
    ledger('progress','append','legacy note'),
    ledger('plan','append',JSON.stringify({id:'legacy',text:'Old plan',owner:{name:'lead'}})),
    ledger('progress','append',JSON.stringify({steps:[{id:'a',status:{}}],stallCount:'4',replans:0})), bill('analyst','0.000000001'),
    bill('analyst','0.10'), bill('analyst',null), bill('lead','0'), bill('reviewer',null)
  ];
  history.append(entries);
  history.append(entries);
  const panel = history.ledger;
  assert.deepEqual(panel.plan.map(({id,owner})=>[id,owner]), [['a','analyst'],['b',undefined]]);
  assert.equal(panel.statuses.get('a'),'working');
  assert.equal(panel.stalls,2);
  assert.deepEqual(panel.facts,['CSV source']);
  assert.deepEqual(panel.decisions,['Use net sales']);
  assert.equal(spendLabel(panel.spend.get('analyst')),'$0.100000001 + unpriced usage');
  assert.equal(spendLabel(panel.spend.get('lead')),'$0.00');
  assert.equal(spendLabel(panel.spend.get('reviewer')),'Price unknown');
  history.append([ledger('plan','remove',JSON.stringify({id:'a',text:'Trace receipts',owner:'analyst'})), ledger('progress','set','legacy note')]);
  assert.deepEqual(panel.plan.map(p=>p.id),['b']);
  assert.equal(panel.stalls,0);
});

test('run summary keeps an unknown price distinct from a priced zero', () => {
  assert.equal(summarySpendLabel(null), 'Price unknown');
  assert.equal(summarySpendLabel('0'), '$0.00');
  assert.equal(summarySpendLabel('0.000000003'), '$0.000000003');
});

test('the Ledger tab keeps who recorded each decision and when, and reports stalls against the limit', () => {
  const history = new ThreadHistory();
  const at = minute => '2026-12-03T09:0' + minute + ':00Z';
  const decide = (seq, op, value, id, minute) => ({ seq, type: 'rolecrew.ledger.updated', payload: { section: 'decisions', op, value },
    actor: { kind: 'agent', id }, at: at(minute) });
  history.append([decide(1, 'append', 'Strip BOM once', 'lead', 1), decide(2, 'append', 'Keep the test small', 'reviewer', 2),
    decide(3, 'remove', 'Strip BOM once', 'lead', 3), decide(4, 'append', 'Strip BOM at file open', 'lead', 4)]);
  assert.deepEqual(history.ledger.decisionRecords.map(d => [d.text, d.actor, d.at]),
    [['Keep the test small', 'reviewer', at(2)], ['Strip BOM at file open', 'lead', at(4)]]);
  assert.deepEqual(history.ledger.decisions, ['Keep the test small', 'Strip BOM at file open'], 'the compact column reads the same entries');
  assert.equal(stallLabel(0), '0 of 3');
  assert.equal(stallLabel(2), '2 of 3');
});

test('the compact ledger beside the thread follows the window width until the owner chooses', () => {
  assert.equal(ledgerBeside(clampLayout({}), 1439), false);
  assert.equal(ledgerBeside(clampLayout({}), 1440), true);
  assert.equal(ledgerBeside(clampLayout({ ledgerBeside: true }), 1024), true);
  assert.equal(ledgerBeside(clampLayout({ ledgerBeside: false }), 1920), false);
  assert.equal(clampLayout({ ledgerBeside: 'yes' }).ledgerBeside, null);
});

test('the ledger follows goal revisions, names authors honestly and tracks the core stall cycle from its write path', async () => {
  const { readFile } = await import('node:fs/promises');
  const { nextStallAction } = await import('../../src/app/renderer/ledger-model.mjs');
  // Written by tests/RoleCrew.Tests.Golden/LedgerCycle.cs through LedgerService and SqliteEventStore.
  const events = JSON.parse(await readFile(new URL('../shared/ledger-cycle.json', import.meta.url), 'utf8'));
  const history = new ThreadHistory();
  const cycle = [];
  for (const event of events) {
    history.append([event]);
    if (event.payload.section === 'progress') cycle.push([history.ledger.stalls, nextStallAction(history.ledger.replans)]);
  }
  const ledger = history.ledger;
  assert.equal(ledger.goal, 'Draft and verify the Q3 report', 'the recorded goal revision replaces the run goal');
  assert.deepEqual(ledger.goals.map(goal => goal.actor), ['lead']);
  assert.deepEqual(ledger.decisionRecords.map(decision => [decision.text, decision.actor]), [
    ['Use the March export', 'lead'],
    ['Keep totals in USD', null],
    ['Stalled 3 rounds in a row; re-plan before the next step.', 'RoleCrew'],
    ['Still stalled after re-planning; asked the owner.', 'RoleCrew']]);
  assert.equal(history.visible('Decisions').find(row => row.text === 'Keep totals in USD').actor, 'Author not recorded');
  // Three stalls re-plan and reset the count; the next three ask the owner and reset the alternation.
  assert.deepEqual(cycle, [[1, 'replan'], [2, 'replan'], [0, 'ask'], [1, 'ask'], [2, 'ask'], [0, 'replan']]);
  const replay = new ThreadHistory();
  replay.append(events);
  assert.deepEqual([replay.ledger.goal, replay.ledger.stalls, replay.ledger.replans], [ledger.goal, 0, 0], 'replay matches live');
});
