import test from 'node:test';
import assert from 'node:assert/strict';
import { ThreadHistory, handoffTraceEvents, workingText } from '../../src/app/renderer/thread-model.mjs';

function fixture() {
  const history = new ThreadHistory();
  let seq = 0;
  const record = (type, payload) => ({ seq: ++seq, at: '2026-11-27T12:00:00Z',
    type, payload, actor: { kind: 'agent', id: 'Lead' } });
  return { history, record };
}

test('stream chunks update one message, replay is idempotent and interruption retains partial text', () => {
  const { history, record } = fixture();
  const ids = { messageId: 'm', turnId: 't' };
  const first = record('message.started', ids);
  const delta = record('message.delta', { ...ids, text: 'Initial findings' });
  history.append([first, delta, delta]);
  assert.equal(history.rows.length, 1);
  assert.equal(history.rows[0].state, 'Streaming');
  history.append([record('turn.interrupted', { turnId: 't', reason: 'cancel' })]);
  assert.equal(history.rows[0].text, 'Initial findings');
  assert.equal(history.rows[0].state, 'Partial');
});

test('group actual tools by turn, preserve handoff details, resolve owner attention', () => {
  const { history, record } = fixture();
  history.append([
    record('tool.started', { turnId:'t', toolCallId:'a', name:'read', argsDigest:'one' }),
    record('tool.started', { turnId:'t', toolCallId:'b', name:'read', argsDigest:'two' }),
    record('tool.completed', { turnId:'t', toolCallId:'a', name:'read', resultDigest:'three', ok:true }),
    record('rolecrew.handoff.started', { handoffId:'h', fromAgent:'Lead', toAgent:'Analyst', task:'Check returns', inputs:['workbook'] }),
    record('rolecrew.approval.requested', { approvalId:'p', detail:'Replace report', kind:'write' })
  ]);
  const [tool] = history.visible('Tools');
  assert.equal(tool.calls.size, 2);
  assert.equal(tool.calls.get('a').resultDigest, 'three');
  assert.equal(history.visible('Handoffs')[0].text, 'Check returns');
  assert.equal(history.visible('Needs you').length, 1);
  history.append([record('rolecrew.approval.decided', { approvalId:'p', decision:'approve' })]);
  assert.equal(history.visible('Needs you').length, 0);
  assert.equal(history.visible('Decisions')[0].state, 'approve');
});

test('10,000 distinct messages remain addressable and streaming keeps the same row identity', () => {
  const { history, record } = fixture();
  history.append(Array.from({ length: 10000 }, (_,i) => record('message.user_posted', {to:'all', text:'Entry '+i})));
  assert.equal(history.visible('All')[9999].text, 'Entry 9999');
  assert.equal(history.rows.length, 10000);
});

test('production dispatch previews enter Needs you and the owner decision survives replay', () => {
  const { history, record } = fixture();
  history.append([record('rolecrew.dispatch.previewed', { previewId:'p', provider:'ollama', model:'local' }),
    record('run.state_changed', {from:'planned', to:'awaiting_approval', reason:'Preview ready'})]);
  assert.equal(history.visible('Needs you')[0].text, 'Dispatch to ollama / local');
  history.append([record('run.state_changed', { from:'awaiting_approval', to:'running', reason:'Owner approved' })]);
  assert.equal(history.visible('Needs you').length, 0);
  assert.equal(history.visible('Decisions')[0].state, 'Approved');
});

test('overlapping handoffs retain their committed ranges across batches and ignore replayed or outside events', () => {
  const { history, record } = fixture();
  const emit = (type, payload) => ({ ...record(type, payload), runId: 'sales' });
  const before = emit('message.user_posted', {text:'Before'});
  const start = id => emit('rolecrew.handoff.started', {handoffId:id, fromAgent:'Lead', toAgent:'Analyst'});
  const end = id => emit('rolecrew.handoff.completed', {handoffId:id, status:'ok'});
  const a = start('a'), b = start('b');
  const evidence = emit('message.delta', {turnId:'t',messageId:'m',text:'[REDACTED]'});
  history.append([before, a, b, evidence]);
  const lastA = end('a'), lastB = end('b');
  history.append([evidence, lastA, lastB, emit('message.user_posted', {text:'After'})]);
  const [first, second] = history.visible('Handoffs');
  const trace = {runId:'sales', handoffId:'a', fromSeq:a.seq, toSeq:evidence.seq};
  assert.deepEqual(handoffTraceEvents(first.trace, trace), [a,b,evidence]);
  assert.deepEqual(handoffTraceEvents(second.trace, {...trace, handoffId:'b', fromSeq:b.seq, toSeq:lastA.seq}), [b,evidence,lastA]);
  assert.deepEqual(handoffTraceEvents(first.trace, {...trace, runId:'other'}), []);
  assert.deepEqual(handoffTraceEvents(first.trace, {...trace, handoffId:'other'}), []);
  assert.equal(first.trace.events, second.trace.events);
  assert.deepEqual(first.trace.events, [a,b,evidence,lastA,lastB]);
  assert.equal(history.handoffEvents, null);
  history.append([start('aborted'), emit('run.state_changed', {to:'cancelled'})]);
  assert.equal(history.handoffEvents, null);
  assert.equal(history.visible('Handoffs').at(-1).trace, undefined);
});

test('huddle replay shows who speaks next and the recorded reason', () => {
  const { history, record } = fixture();
  const event = record('rolecrew.huddle.speaker_selected', { agentId:'analyst', strategy:'rule-based', reason:'The lead mentioned @analyst.' });
  history.append([event, event]);
  const [choice] = history.visible('Decisions');
  assert.match(choice.text, /analyst/);
  assert.equal(choice.note, event.payload.reason);
  assert.equal(history.visible('Needs you').length, 0);
});

test('a started turn shows who is working and for how long until text, a tool or the end arrives (QA-02)', () => {
  const { history, record } = fixture();
  history.append([record('turn.started', { turnId: 't' })]);
  assert.deepEqual(history.working, { agent: 'Lead', since: '2026-11-27T12:00:00Z' });
  assert.equal(workingText(history.working, Date.parse('2026-11-27T12:02:10Z')), 'Lead is working · 2m 10s');
  assert.equal(workingText(history.working, Date.parse('2026-11-27T12:00:04Z')), 'Lead is working · 4s');
  history.append([record('message.started', { turnId: 't', messageId: 'm' })]);
  assert.equal(history.working, null);
  history.append([record('turn.started', { turnId: 'u' }), record('tool.started', { turnId: 'u', toolCallId: 'a', name: 'list_files', argsDigest: 'x' })]);
  assert.equal(history.working, null);
  history.append([record('turn.started', { turnId: 'v' }), record('run.state_changed', { from: 'running', to: 'failed', reason: 'x' })]);
  assert.equal(history.working, null);
});
