import test from 'node:test';
import assert from 'node:assert/strict';
import { ThreadHistory } from '../../src/app/renderer/thread-model.mjs';
import { briefingFor, reviewDigest } from '../../src/app/renderer/briefing-model.mjs';

function runHistory() {
  const history = new ThreadHistory();
  const record = (type, actor, payload) => history.append([{seq:history.lastSeq+1,type,actor,payload}]);
  const push = (type,actor,p) => {
    if (p.messageId) p={...p,turnId:p.messageId+'-turn'};
    record(type,actor,p);
    if(type==='message.completed') record('turn.completed',{kind:'system'},{turnId:p.turnId,stopReason:'completed'});
  };
  push('message.user_posted',{kind:'user',id:'owner'},{text:'Sales!D7 = 120\nSales!D8 = -20\n[query: refunds] Two returns\n[file: notes.csv] Values are provisional'});
  push('message.user_posted',{kind:'agent',id:'analyst'},{text:'Sales!Z99 = 999'});
  push('message.completed',{kind:'agent',id:'debate-skeptic'},{messageId:'b',text:'Check the refund at Sales!D8.'});
  push('message.completed',{kind:'agent',id:'debate-editor'},{messageId:'c',text:'Net sales = 100 (Sales!D7 and Sales!D8).\n[query: refunds] records two returns.\n[file: notes.csv] marks them provisional.\nMissing Sales!Z99.'});
  return {history,push};
}
test('briefing links claims to owner-recorded source excerpts, exposes objections, flags missing evidence',()=>{
  const {history}=runHistory();
  const doc=briefingFor(history);
  assert.equal(doc.author,'debate-editor');
  assert.deepEqual(doc.claims.map(c=>c.sources.map(s=>s.label)),[['Sales!D7','Sales!D8'],['refunds'],['notes.csv'],[]]);
  assert.equal(doc.claims[0].sources[1].quote,'Sales!D8 = -20');
  assert.deepEqual(doc.claims[0].objections.map(o=>o.text),['Check the refund at Sales!D8.']);
  assert.equal(doc.unsupported,1);
});
test('each named source must resolve, and an ambiguous source remains unsupported',()=>{
  const {history,push}=runHistory();
  push('message.user_posted',{kind:'user',id:'owner'},{text:'Sales!D7 = 99'});
  push('message.completed',{kind:'agent',id:'debate-editor'},{messageId:'d',text:'See Sales!D7 or Sales!D8, plus Sales!Z98.'});
  const doc=briefingFor(history);
  assert.deepEqual(doc.claims[0].missing,['Sales!D7','Sales!Z98']);
  assert.equal(doc.unsupported,1);
});
test('approval fingerprint binds actual evidence, objections and text to a completed document',async()=>{
  const {history,push}=runHistory();
  const first=await reviewDigest(briefingFor(history));
  push('message.delta',{kind:'agent',id:'debate-editor'},{messageId:'next',text:'New estimate'});
  assert.equal(await reviewDigest(briefingFor(history)),first);
  push('message.completed',{kind:'agent',id:'debate-editor'},{messageId:'next',text:' at Sales!D7.'});
  assert.notEqual(await reviewDigest(briefingFor(history)),first);
});

test('a completed message from a failed turn cannot become a draft',()=>{
  const {history}=runHistory();
  history.append([
    {seq:100,type:'message.completed',actor:{kind:'agent',id:'debate-editor'},payload:{messageId:'stale',turnId:'failed',text:'Bogus reply.'}},
    {seq:101,type:'turn.completed',actor:{kind:'system'},payload:{turnId:'failed',stopReason:'failed'}}
  ]);
  assert.ok(!briefingFor(history).choices.some(c=>c.key==='message:stale'));
});
test('a second sentence cannot borrow evidence from a preceding sentence',()=>{
  const {history,push}=runHistory();
  push('message.completed',{kind:'agent',id:'editor'},{messageId:'mixed',text:'Net is 120 (Sales!D7). Refunds doubled.'});
  assert.equal(briefingFor(history).unsupported,1);
});

test('quoted sheet identity and quarter labels survive citation matching',()=>{
  const {history,push}=runHistory();
  push('message.user_posted',{kind:'user',id:'owner'},{text:"'O''Brien'!E1 = 10\n'Sales$'!F1 = 12"});
  const draft = text => {
    push('message.completed',{kind:'agent',id:'editor'},{messageId:text,text});
    return briefingFor(history).claims[0];
  };
  assert.deepEqual(draft("See 'Brien'!E1 and Sales!F1.").missing,["'Brien'!E1","Sales!F1"]);
  assert.deepEqual(draft("Q3 net sales use 'O''Brien'!$E$1 and 'Sales$'!F1.").missing,[]);
  assert.deepEqual(draft("See cells Q3 and D7.").missing,['Q3']);
  push('message.user_posted',{kind:'user',id:'owner'},{text:'Sales!Q3 = 0'});
  assert.deepEqual(draft("Q3 sales doubled.").sources,[]);
  assert.equal(draft("See cell Q3.").sources[0].label,'Sales!Q3');
});

test('huddle control trailers are omitted from the document and preserved in the thread',()=>{
  const {history,push}=runHistory();
  push('run.created',{kind:'system'},{speakerSelection:'model-selected'});
  for(const trailer of ['Next speaker: debate-skeptic','Huddle complete']) {
    push('message.completed',{kind:'agent',id:'editor'},{messageId:trailer,text:'Sales were 120 (Sales!D7).\n'+trailer});
    const doc=briefingFor(history);
    assert.equal(doc.unsupported,0);
    assert.equal(doc.claims.length,1);
    assert.ok(history.rows.find(row=>row.key===doc.key).text.endsWith(trailer));
  }
  push('message.completed',{kind:'agent',id:'editor'},{messageId:'control',text:'Huddle complete'});
  assert.ok(!briefingFor(history).choices.some(c=>c.key==='message:control'));
});

test('unqualified spreadsheet cells resolve only when the recorded sheet is unique',()=>{
  const {history,push}=runHistory();
  push('message.completed',{kind:'agent',id:'editor'},{messageId:'short',text:'Cells D7 and D8 total 100.'});
  assert.deepEqual(briefingFor(history).claims[0].sources.map(s=>s.label),['Sales!D7','Sales!D8']);
  push('message.user_posted',{kind:'user',id:'owner'},{text:'Returns!D7 = 14'});
  assert.deepEqual(briefingFor(history).claims[0].missing,['D7']);
});

test('uncaptured shorthand and a range cannot borrow a known endpoint',()=>{
  const {history,push}=runHistory();
  push('message.completed',{kind:'agent',id:'editor'},{messageId:'mixedCells',text:'Cells D7 and D99 total 220.'});
  assert.deepEqual(briefingFor(history).claims[0].missing,['D99']);
  push('message.completed',{kind:'agent',id:'editor'},{messageId:'range',text:'D7:D8 total 100.'});
  assert.deepEqual(briefingFor(history).claims[0].missing,['D7:D8']);
  push('message.completed',{kind:'agent',id:'editor'},{messageId:'quoted',text:"Total for 'Sales'!D7 was 120."});
  assert.equal(briefingFor(history).unsupported,0);
});
