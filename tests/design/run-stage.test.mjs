import test from 'node:test';
import assert from 'node:assert/strict';
import { ThreadHistory } from '../../src/app/renderer/thread-model.mjs';
import { stageView, stageLayout } from '../../src/app/renderer/run-stage-model.mjs';

function journal() {
  const history = new ThreadHistory(), events = [];
  function add(type, payload) {
    events.push({ seq: events.length + 1, at: '2026-11-28T06:00:00Z', actor: { kind: 'system' }, type, payload });
    history.append(events.slice(-1));
    return stageView(history, {});
  }
  add('run.created', { lead: { agentId: 'lead' }, workers: [{ agentId: 'reviewer' }, { agentId: 'writer' }] });
  return { history, events, add };
}
const active = view => view.links.filter(link => link.flow).map(({ from, to, tone, label }) => [from, to, tone, label]);

test('retrying a failed reply keeps the speaking position', () => {
  const { add } = journal();
  add('rolecrew.huddle.speaker_selected', { agentId: 'lead' });
  add('turn.started', { agentId: 'lead', turnId: 'first' });
  add('turn.completed', { turnId: 'first', stopReason: 'failed' });
  assert.equal(add('turn.started', { agentId: 'lead', turnId: 'again' }).turns, 1);
});

test('one live handoff yields to an approval, resumes, then settles identically on replay', () => {
  const { add, events } = journal();
  const start = add('rolecrew.handoff.started', { handoffId: 'h', fromAgent: 'lead', toAgent: 'reviewer', task: 'Check it' });
  assert.deepEqual(active(start), [['lead', 'reviewer', 'accent', 'handoff']]);
  assert.equal(start.nodes[1].state, 'working');
  assert.equal(start.links.find(l => l.to === 'writer').tone, 'pending');
  add('turn.started', { turnId: 't', agentId: 'reviewer' });
  const waiting = add('rolecrew.approval.requested', { approvalId: 'a', agentId: 'reviewer', kind: 'write', detail: 'Edit the report' });
  assert.deepEqual(active(waiting), [['reviewer', null, 'waiting', 'approval']]);
  assert.match(waiting.summary, /reviewer.*Waiting for you/);
  assert.equal(waiting.steps.some(step => step.badge === 'Waiting for you'), true);
  const resumed = add('rolecrew.approval.decided', { approvalId: 'a', decision: 'approve' });
  assert.deepEqual(active(resumed), active(start));
  add('turn.completed', { turnId: 't', stopReason: 'completed' });
  const final = add('rolecrew.handoff.completed', { handoffId: 'h', status: 'completed' });
  assert.deepEqual(active(final), []);
  assert.equal(final.links.find(l => l.to === 'reviewer').label, 'checked');
  assert.equal(final.nodes[1].status, 'Done');
  assert.equal(final.handoffs[0].state, 'completed');
  const replay = new ThreadHistory();
  replay.append([...events, ...events]);
  assert.deepEqual(stageView(replay, {}), final);
});

test('speaker, tool, ledger and approval events update the same stage without guessing a task', () => {
  const { add } = journal();
  add('turn.started', { agentId: 'lead', turnId: '1' });
  add('turn.completed', { turnId: '1', stopReason: 'completed' });
  add('rolecrew.huddle.speaker_selected', { agentId: 'writer' });
  add('turn.started', { agentId: 'writer', turnId: '2' });
  add('tool.completed', { turnId: '2', toolCallId: 'read', name: 'read_file', ok: true });
  add('rolecrew.ledger.updated', { section: 'plan', op: 'set', value: JSON.stringify({ id: 'step', text: 'Edit', owner: 'writer' }) });
  add('rolecrew.ledger.updated', { section: 'progress', op: 'set',
    value: JSON.stringify({ steps: [{ id: 'step', status: 'working' }], stallCount: 0, replans: 0 }) });
  const pending = add('rolecrew.approval.requested', { approvalId: 'a', agentId: 'writer', kind: 'write', detail: 'Edit' });
  assert.equal(pending.turns, 2);
  assert.equal(pending.reads, 1);
  assert.equal(pending.steps[0].badge, 'Waiting for you');
  assert.equal(pending.nodes[0].state, 'done');
  assert.equal(pending.nodes[2].state, 'waiting');
  assert.equal(pending.nodes[1].status, 'Idle');
  const stopped = add('run.state_changed', { to: 'cancelled' });
  assert.deepEqual(active(stopped), []);
  assert.doesNotMatch(stopped.summary, /Working|Waiting for you/);
  assert.ok(stopped.steps.every(step => !step.badge));
});

test('agent state changes, interruptions and failed handoffs never masquerade as success', () => {
  const { add } = journal();
  add('rolecrew.handoff.started', { handoffId: 'h', fromAgent: 'lead', toAgent: 'writer', task: 'Edit' });
  add('turn.started', { turnId: '1', agentId: 'writer' });
  const blocked = add('rolecrew.agent.state_changed', { agentId: 'writer', state: 'blocked' });
  assert.deepEqual(active(blocked), []);
  add('turn.interrupted', { turnId: '1' });
  const failed = add('rolecrew.handoff.completed', { handoffId: 'h', status: 'failed' });
  assert.equal(failed.nodes[2].status, 'Failed');
  assert.deepEqual(active(failed), []);
  assert.ok(!failed.links.some(link => link.label === 'checked'));
});

test('one through five agents fit without overlapping, with board positions for three', () => {
  for (let n = 1; n <= 5; n++) {
    const { cards, height } = stageLayout(n);
    assert.equal(cards.length, n + 1);
    assert.ok(cards.every(c => c.top >= 0 && c.top + 96 <= height));
    if (n === 3) assert.deepEqual(cards.map(c => [c.left, c.top]), [[16, 100], [232, 80], [508, 178], [508, 26]]);
    for (let i = 3; i < cards.length; i++) assert.ok(cards[i - 1].top - cards[i].top >= 100);
  }
});

test('a stale summary cannot reopen a settled dispatch, and reconciliation is not an approval', () => {
  const h = new ThreadHistory();
  const run = { agents: [{ agentId: 'assistant', name: 'assistant', model: 'local', state: 'awaiting_approval' }] };
  const actor = { kind: 'system' };
  h.append([{ seq: 1, type: 'rolecrew.dispatch.previewed', actor, payload: { agentId: 'assistant', previewId: 'p' } }]);
  assert.deepEqual(active(stageView(h, run)), [['assistant', null, 'waiting', 'approval']]);
  h.append([{ seq: 2, type: 'rolecrew.approval.decided', actor, payload: { approvalId: 'p', decision: 'approve' } }]);
  assert.deepEqual(active(stageView(h, run)), []);
  run.agents[0].state = 'uncertain';
  assert.deepEqual(active(stageView(h, run)), []);
  assert.match(stageView(h, run).summary, /Needs reconciliation/);
});

test('a round-robin speaker takes the active link until the turn ends', () => {
  const { add } = journal();
  add('rolecrew.huddle.speaker_selected', { agentId: 'writer' });
  const turn = add('turn.started', { turnId: 't', agentId: 'writer' });
  assert.deepEqual(active(turn), [['lead', 'writer', 'accent', 'turn']]);
  assert.equal(turn.nodes[2].status, 'Thinking');
  assert.equal(add('message.started', { turnId: 't', messageId: 'msg' }).nodes[2].status, 'Working');
  assert.deepEqual(active(add('turn.completed', { turnId: 't', stopReason: 'completed' })), []);
});

test('an interrupted write stays uncertain until its recorded reconciliation, including on replay', () => {
  for (const [decision, status] of [['already_applied', 'Done'], ['retry', 'Interrupted'], ['stop', 'Stopped']]) {
    const { add, events } = journal();
    add('turn.started', { turnId: 't', agentId: 'writer' });
    add('turn.interrupted', { turnId: 't', mayHaveWritten: true, reason: 'crash' });
    const uncertain = add('run.state_changed', { to: 'needs_reconciliation' });
    assert.equal(uncertain.nodes[2].status, 'Needs reconciliation');
    assert.equal(uncertain.links[2].label, 'check');
    assert.deepEqual(active(uncertain), []);
    add('rolecrew.turn.reconciled', { turnId: 't', decision });
    const resolved = add('run.state_changed', { to: decision === 'stop' ? 'cancelled' : 'running' });
    const replay = new ThreadHistory();
    replay.append(events);
    assert.equal(resolved.nodes[2].status, status);
    assert.deepEqual(stageView(replay, {}), resolved);
    if (decision === 'retry') assert.equal(add('turn.started', { turnId: 't', agentId: 'writer' }).turns, 1);
  }
});

test('tool continuations keep the same speaker and count as one speaking turn', () => {
  const { add } = journal();
  add('rolecrew.huddle.speaker_selected', { agentId: 'writer' });
  add('turn.started', { turnId: 'a', agentId: 'writer' });
  add('turn.completed', { turnId: 'a', stopReason: 'completed' });
  add('rolecrew.huddle.continued', { turnId: 'a', agentId: 'writer' });
  const approve = add('rolecrew.approval.requested', { approvalId: 'p', kind: 'every_step', agentId: 'writer' });
  assert.equal(approve.turns, 1);
  assert.deepEqual(active(approve), [['writer', null, 'waiting', 'approval']]);
  add('rolecrew.approval.decided', { approvalId: 'p', decision: 'approve' });
  const follow = add('turn.started', { turnId: 'b', agentId: 'writer' });
  assert.equal(follow.turns, 1);
  assert.deepEqual(active(follow), [['lead', 'writer', 'accent', 'turn']]);
});

test('a turnless owner question waits behind an uncertain write and reopens only after recovery', () => {
  for (const stop of [false, true]) {
    const { history, add } = journal();
    add('turn.started', { turnId: 't', agentId: 'writer' });
    add('rolecrew.approval.requested', { approvalId: 'q', kind: 'ask_human', turnId: null, agentId: 'writer', detail: 'Which region?' });
    add('run.state_changed', { to: 'awaiting_approval' });
    add('turn.interrupted', { turnId: 't', mayHaveWritten: true, reason: 'crash' });
    add('run.state_changed', { from: 'awaiting_approval', to: 'needs_reconciliation' });
    assert.equal(history.visible('Needs you').length, 0);
    add('rolecrew.turn.reconciled', { turnId: 't', decision: stop ? 'stop' : 'already_applied' });
    const result = add('run.state_changed', { to: stop ? 'cancelled' : 'running' });
    assert.deepEqual(active(result), []);
    if (stop) assert.equal(history.visible('Needs you').length, 0);
    else {
      const restored = add('run.state_changed', { to: 'awaiting_approval' });
      assert.equal(history.visible('Needs you')[0]?.approvalId, 'q');
      assert.deepEqual(active(restored), [['writer', null, 'waiting', 'approval']]);
      assert.deepEqual(active(add('rolecrew.approval.decided', { approvalId: 'q', decision: 'approve' })), []);
    }
  }
});
