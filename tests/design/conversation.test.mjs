import test from 'node:test';
import assert from 'node:assert/strict';
import { ThreadHistory } from '../../src/app/renderer/thread-model.mjs';
import { editPreview, conversationFilters, conversationItems, memberRole, toolSummary } from '../../src/app/renderer/conversation-model.mjs';
import { clockTime } from '../../src/app/renderer/run-header-model.mjs';

// RD-05 part 3: the Workbench conversation shows what the owner and agents said, one line for each turn's tools,
// and the approvals. Speaker picks, state sentences and handoffs are crew activity, not conversation.
test('a compact edit uses the single file revision recorded before this request', () => {
  const path = 'src/main.js', approval = { pending: true, requestSeq: 3, request: { kind: 'write', proposalId: 'p', files: [path] } };
  const first = { path, seq: 2, added: 1, removed: 1, patch: '@@ -1 +1 @@\n-before\n+after' };
  const later = { path, seq: 4, patch: '+unrelated' };
  const diffs = new Map([['p', { id: 'p', files: new Map([[path, later]]), history: new Map([[path, [first, later]]]) }]]);
  const view = editPreview(approval, diffs);
  assert.deepEqual(view.lines.map(line => line.text), ['before', 'after']);
  assert.deepEqual([view.added, view.removed], [1, 1]);
  assert.equal(editPreview({ ...approval, requestSeq: 1 }, diffs), null);
  assert.equal(editPreview({ ...approval, pending: false }, diffs), null);
  for (const extra of [{ kind: 'command' }, { files: [path, 'b'] }, { proposalId: null }])
    assert.equal(editPreview({ ...approval, request: { ...approval.request, ...extra } }, diffs), null);
});

test('a two-line edit preview includes both sides of a block replacement', () => {
  const path = 'cart.py', approval = { pending: true, requestSeq: 2, request: { kind: 'write', proposalId: 'p', files: [path] } };
  function lines(patch) {
    const revision = { path, seq: 1, patch };
    const diffs = new Map([['p', { id: 'p', files: new Map([[path, revision]]), history: new Map([[path, [revision]]]) }]]);
    return editPreview(approval, diffs).lines.map(line => [line.kind, line.text]);
  }
  assert.deepEqual(lines('@@ -1,2 +1,2 @@\n-old\n-removed\n+new\n+extra'), [['del', 'old'], ['add', 'new']]);
  assert.deepEqual(lines('@@ -1,0 +1,3 @@\n+a\n+b\n+c'), [['add', 'a'], ['add', 'b']]);
  assert.deepEqual(lines('@@ -1,3 +1,0 @@\n-a\n-b\n-c'), [['del', 'a'], ['del', 'b']]);
});

function run() {
  const history = new ThreadHistory();
  let seq = 0;
  const event = (type, payload, actor = { kind: 'agent', id: 'patch-author' }) =>
    ({ seq: ++seq, at: '2026-11-28T06:00:05Z', type, payload, actor });
  history.append([
    event('run.created', { speakerSelection: 'round-robin',
      lead: { agentId: 'patch-author', model: 'qwen3:8b', writes: true, instructions: 'Fix the bug.' },
      workers: [{ agentId: 'debate-skeptic', model: 'qwen3:4b', writes: false },
        { agentId: 'patch-reviewer', model: 'gemma3:4b', writes: false }] }, { kind: 'system' }),
    event('message.user_posted', { text: 'Fix the returns calculation\nRefunded units are counted twice.' }, { kind: 'user', id: 'owner' }),
    event('rolecrew.dispatch.previewed', { previewId: 'd', provider: 'ollama', model: 'qwen3:8b' }, { kind: 'system' }),
    event('run.state_changed', { from: 'awaiting_approval', to: 'running', reason: 'Dispatch approved.' }, { kind: 'user', id: 'owner' }),
    event('rolecrew.huddle.speaker_selected', { agentId: 'debate-skeptic', reason: 'Next in crew roster order.' }, { kind: 'system' }),
    event('message.started', { messageId: 'm1', turnId: 't1' }, { kind: 'agent', id: 'debate-skeptic' }),
    event('message.completed', { messageId: 'm1', turnId: 't1', text: 'Are refunds deduplicated upstream?' }, { kind: 'agent', id: 'debate-skeptic' }),
    event('tool.started', { turnId: 't2', toolCallId: 'a', name: 'read_file', summary: 'src/Returns.cs' }),
    event('tool.completed', { turnId: 't2', toolCallId: 'a', name: 'read_file', ok: true }),
    event('tool.started', { turnId: 't2', toolCallId: 'b', name: 'read_file', summary: 'tests/ReturnsTests.cs' }),
    event('tool.completed', { turnId: 't2', toolCallId: 'b', name: 'read_file', ok: true }),
    event('tool.started', { turnId: 't2', toolCallId: 'c', name: 'run_tests' }),
    event('tool.completed', { turnId: 't2', toolCallId: 'c', name: 'run_tests', ok: true }),
    event('message.started', { messageId: 'm2', turnId: 't2' }),
    event('message.completed', { messageId: 'm2', turnId: 't2', text: 'They are not.' }),
    event('rolecrew.approval.requested', { approvalId: 'w', agentId: 'patch-author', kind: 'write', detail: 'Apply the fix' })
  ]);
  return history;
}

test('the conversation keeps the owner, agent messages and approvals, and leaves crew activity out', () => {
  const items = conversationItems(run(), 'All');
  assert.deepEqual(items.map(item => item.kind + ':' + item.actor),
    ['user:You', 'message:debate-skeptic', 'message:patch-author', 'decision:patch-author']);
  assert.equal(items[0].text, 'Fix the returns calculation\nRefunded units are counted twice.');
});

test('handoffs move to Crew activity and stay in the Native log', () => {
  const history = run();
  history.append([{ seq: 300, at: '2026-11-28T06:01:00Z', type: 'rolecrew.handoff.started',
    payload: { handoffId: 'h', fromAgent: 'patch-author', toAgent: 'patch-reviewer', task: 'Review the fix', inputs: [] }, actor: { kind: 'system' } }]);
  assert.ok(!conversationItems(history, 'All').some(row => row.kind === 'handoff'));
  assert.equal(history.visible('Handoffs').length, 1);
});

test('a turn\'s tool calls ride on that turn\'s message, even when they came first', () => {
  const [, skeptic, author] = conversationItems(run(), 'All');
  assert.equal(skeptic.tools, undefined);
  assert.equal(toolSummary(author.tools), 'Read 2 files · ran 1 test');
});

test('tools from a turn with no message stay in the conversation as their own line', () => {
  const history = run();
  let seq = 100;
  history.append([{ seq: ++seq, at: '2026-11-28T06:01:00Z', type: 'tool.started',
    payload: { turnId: 't3', toolCallId: 'x', name: 'search', summary: 'RefundedUnits' }, actor: { kind: 'agent', id: 'patch-reviewer' } }]);
  const last = conversationItems(history, 'All').at(-1);
  assert.equal(last.kind, 'tools');
  assert.equal(toolSummary(last), 'Ran 1 search · running');
});

test('To you shows what needs the owner, and a settled run start is not shown at all', () => {
  const history = run();
  assert.deepEqual(conversationFilters, ['All', 'To you']);
  assert.deepEqual(conversationItems(history, 'To you').map(item => item.approvalId), ['w']);
  assert.ok(!conversationItems(history, 'All').some(item => item.approvalId === 'd'));
});

test('a member\'s dispatch approval leaves the conversation once it is settled', () => {
  const history = run();
  let seq = 200;
  const at = '2026-11-28T06:00:09Z', system = { kind: 'system' };
  history.append([
    { seq: ++seq, at, type: 'rolecrew.approval.requested', payload: { approvalId: 'd2', previewId: 'd2', kind: 'every_step', detail: 'Send the instruction to qwen3:8b' }, actor: system },
    { seq: ++seq, at, type: 'rolecrew.approval.decided', payload: { approvalId: 'd2', decision: 'approve' }, actor: { kind: 'user', id: 'owner' } }]);
  assert.ok(!conversationItems(history, 'All').some(item => item.approvalId === 'd2'));
  // A write request cites the turn's preview; it stays once decided.
  history.append([
    { seq: ++seq, at, type: 'rolecrew.approval.requested', payload: { approvalId: 'w2', previewId: 'd2', kind: 'write', detail: 'Write a.cs' }, actor: system },
    { seq: ++seq, at, type: 'rolecrew.approval.decided', payload: { approvalId: 'w2', decision: 'approve' }, actor: { kind: 'user', id: 'owner' } }]);
  assert.ok(conversationItems(history, 'All').some(item => item.approvalId === 'w2'));
  assert.ok(!conversationItems(history, 'To you').some(item => item.approvalId === 'w2'), 'a settled write no longer needs you');
});

test('the dispatch preview shows while it waits for the owner', () => {
  const history = new ThreadHistory();
  history.append([{ seq: 1, at: '2026-11-28T06:00:00Z', type: 'rolecrew.dispatch.previewed',
    payload: { previewId: 'd', provider: 'ollama', model: 'qwen3:8b' }, actor: { kind: 'system' } }]);
  assert.deepEqual(conversationItems(history, 'To you').map(item => item.approvalId), ['d']);
});

test('each message names the model its member runs on and the tile its role draws', () => {
  const history = run();
  assert.equal(history.members.get('debate-skeptic').model, 'qwen3:4b');
  assert.equal(memberRole(history.members.get('patch-author'), 'patch-author'), 'author');
  assert.equal(memberRole(history.members.get('patch-reviewer'), 'patch-reviewer'), 'reviewer');
  assert.equal(memberRole(history.members.get('debate-skeptic'), 'debate-skeptic'), 'skeptic');
  assert.equal(memberRole({ instructions: 'Find every read site.' }, 'helper'), 'agent');
});

test('tool summaries say what happened in words, and count failures', () => {
  const calls = list => ({ calls: new Map(list.map((call, i) => [String(i), call])) });
  assert.equal(toolSummary(calls([{ name: 'list_files', ok: true }, { name: 'propose_write', ok: true }])),
    'Listed 1 folder · proposed 1 edit');
  assert.equal(toolSummary(calls([{ name: 'search', ok: true }, { name: 'search', ok: false }])), 'Ran 2 searches · 1 failed');
  assert.equal(toolSummary(calls([{ name: 'shell', ok: true }, { name: 'web_fetch', ok: true }])), 'Used 2 other tools');
  assert.equal(toolSummary(calls([{ name: 'Search', ok: true }, { name: 'grep', ok: true }, { name: 'Read', ok: true }])),
    'Read 1 file · ran 2 searches');
});

test('message times are hours and minutes on a 24-hour clock', () => {
  assert.match(clockTime('2026-11-28T06:00:05Z'), /^\d{2}:\d{2}$/);
  assert.equal(clockTime('not a time'), '');
});
