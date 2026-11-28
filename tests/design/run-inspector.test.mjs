import test from 'node:test';
import assert from 'node:assert/strict';
import { traceRows, spanTiming, readTrace, traceRefresh, traceRange } from '../../src/app/renderer/inspector-model.mjs';

test('a trace preserves siblings in time order and nests the child under its recorded parent', () => {
  const span = (spanId, parentSpanId, first, last) => ({
    spanId, parentSpanId, name:spanId, startedAt:new Date(first).toISOString(), endedAt:last == null ? null : new Date(last).toISOString()
  });
  const found = traceRows([span('worker','lead',1100,1400), span('open','worker',1150,null), span('lead',null,1000,2000), span('sibling','lead',1500,1700)]);
  assert.deepEqual(found.map(row=>[row.span.spanId,row.depth]), [['lead',0],['worker',1],['open',2],['sibling',1]]);
  assert.deepEqual(spanTiming(found[1].span,1000,2000), {offset:10,width:30,duration:300});
  assert.equal(spanTiming(found[2].span,1000,2000).duration,null);
  assert.equal(traceRows([span('orphan','missing',2000,2000)]).length,1);
});

test('large traces join repeated spans across cursor pages', async () => {
  const calls = [];
  const client = {request:async (method, params) => {
    calls.push([method,params]);
    return params.afterSeq ? {spans:[{spanId:'a', events:[{seq:4}]}]}
      : {spans:[{spanId:'a',events:[{seq:1}]}],nextSeq:3};
  }};
  const rows = await readTrace(client,'r',new AbortController().signal);
  assert.deepEqual(rows,[{spanId:'a',events:[{seq:1},{seq:4}]}]);
  assert.deepEqual(calls[1],['inspector.spans',{runId:'r',afterSeq:3}]);
});

test('an open chat extends the ruler to its latest streamed event', () => {
  const span = {startedAt:new Date(1000).toISOString(),events:[{at:new Date(1500).toISOString()}]};
  assert.deepEqual(traceRange([span]),[1000,1500]);
  assert.equal(spanTiming(span,...traceRange([span])).width,100);
});

test('live updates finish the pending page and coalesce subsequent refreshes', async () => {
  const gate = Promise.withResolvers();
  let calls = 0;
  const published = [];
  const client = { request: async (_,params) => {
    calls++;
    if (calls === 1) { await gate.promise; return {spans:[],nextSeq:2}; }
    return {spans:[{spanId:params.afterSeq ? 'from-page-two' : 'updated'}]};
  }};
  const refresh = traceRefresh(client,'r',rows=>published.push(rows[0].spanId),assert.fail);
  const first = refresh.request();
  refresh.request();
  refresh.request();
  gate.resolve();
  await first;
  assert.deepEqual(published,['from-page-two','updated']);
  assert.equal(calls,3);
  refresh.stop();
  await refresh.request();
  assert.equal(calls,3);
});
