import test from 'node:test';
import assert from 'node:assert/strict';
import { ThreadHistory } from '../../src/app/renderer/thread-model.mjs';
import { spendLabel, summarySpendLabel } from '../../src/app/renderer/ledger-model.mjs';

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
