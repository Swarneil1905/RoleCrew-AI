import test from 'node:test';
import assert from 'node:assert/strict';
import { attention, groups, isStalled, summary } from '../../src/app/renderer/mission-model.mjs';

const agent = (agentId, state, writes = false) => ({ agentId, name: agentId, runtime: 'ollama', kind: 'model', state, writes, model: 'qwen3' });
const run = (runId, state, extra = {}) => ({ runId, crewId: 'crew:bug-fix', goal: runId + ' goal', state, pendingApprovals: 0, agents: [], updatedAt: '2026-12-05T10:00:00Z', ...extra });

test('the summary counts live runs only', () => {
  const runs = [run('a', 'running'), run('b', 'awaiting_approval', { pendingApprovals: 1 }), run('c', 'needs_reconciliation'), run('d', 'completed')];
  const { active, waiting, stalled } = summary(runs, new Date('2026-12-05T12:00:00Z'));
  assert.deepEqual([active, waiting, stalled], [1, 1, 1]);
});

test('an interrupted agent marks its run stalled', () => {
  assert.equal(isStalled(run('a', 'paused', { agents: [agent('x', 'retryable')] })), true);
  assert.equal(isStalled(run('a', 'running', { agents: [agent('x', 'working')] })), false);
});

test('cards describe what each agent may do, and ended runs are left out', () => {
  const [only] = groups([run('a', 'running', { agents: [agent('w', 'working', true), agent('r', 'idle')] }), run('z', 'failed')]);
  assert.equal(only.cards.length, 2);
  assert.match(only.cards[0].line, /change files/);
  assert.match(only.cards[1].line, /cannot change files/);
  assert.equal(groups([run('z', 'failed')]).length, 0);
});

test('attention lists approvals, stalled runs and budget use from recorded fields', () => {
  const items = attention([run('a', 'awaiting_approval', { pendingApprovals: 2, spentUsd: '0.80', budgetUsd: '1.00' }), run('b', 'needs_reconciliation')]);
  assert.deepEqual(items.map(item => item.kind), ['Approval', 'Budget', 'Stalled']);
  assert.match(items[0].text, /2 items/);
  assert.match(items[1].text, /80%/);
});
