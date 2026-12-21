import assert from 'node:assert/strict';
import { test } from 'node:test';
import { exportListed, readyForEdit, nativeStats, spendCell, stepLabel, sortRuns, todaySpend, allowedMessage, barMessage, messageFor, statusLabel, crewLabel, tone } from '../../src/app/renderer/layouts/native-model.mjs';

const run = (runId, extra) => ({ runId, crewId: 'crew:bug-fix', goal: runId, state: 'running', lastSeq: 1, updatedAt: '2026-12-05T10:00:00Z', ...extra });

test('export names failed transcripts and continues through the remaining rows', async () => {
  const saved = [];
  const rows = [run('one'), run('two'), run('three')];
  const result = await exportListed(rows, async item => {
    if (item.runId === 'two') throw Error('not available');
    saved.push(item.runId);
  });
  assert.deepEqual(saved, ['one', 'three']);
  assert.equal(result, 'Saved 2 of 3 transcripts. Couldn’t export Two.');
  assert.equal(await exportListed(rows, async () => {}), 'Saved 3 transcripts.');
});

test('a cited edit waits for its recorded history before approval', () => {
  const edit = { proposalId: 'p', seq: 12 };
  assert.equal(readyForEdit(edit, 11, ''), false);
  assert.equal(readyForEdit(edit, 12, 'History unavailable'), false);
  assert.equal(readyForEdit(edit, 12, ''), true);
  assert.equal(readyForEdit({ seq: 12 }, 0, ''), true);
});

test('sorts by each column, flips direction and keeps listed order for ties', () => {
  const runs = [run('b', { spentUsd: '0.5', crewName: 'Docs' }), run('a', { spentUsd: '0.1', crewName: 'Bug fix' }), run('c', { spentUsd: null })];
  assert.deepEqual(sortRuns(runs, 'goal', 'asc').map(r => r.runId), ['a', 'b', 'c']);
  assert.deepEqual(sortRuns(runs, 'goal', 'desc').map(r => r.runId), ['c', 'b', 'a']);
  assert.deepEqual(sortRuns(runs, 'spend', 'desc').map(r => r.runId), ['b', 'a', 'c']);
  assert.deepEqual(sortRuns(runs, 'crew', 'asc').map(r => r.runId), ['a', 'c', 'b']);
  assert.deepEqual(sortRuns(runs, 'status', 'asc').map(r => r.runId), ['b', 'a', 'c']);
  assert.deepEqual(runs.map(r => r.runId), ['b', 'a', 'c'], 'input is not mutated');
});

test('status text and tone follow the run, and a pending approval wins', () => {
  assert.equal(statusLabel(run('x')), 'Working');
  assert.equal(statusLabel(run('x', { state: 'paused' })), 'Paused');
  assert.equal(statusLabel(run('x', { pendingApprovals: 1 })), 'Needs you');
  assert.equal(tone(run('x', { pendingApprovals: 1 })), 'waiting');
  assert.equal(tone(run('x', { state: 'failed' })), 'danger');
  assert.equal(crewLabel(run('x')), 'Bug fix');
});

test('today spend excludes earlier days and stays unknown for missing or cross-day charges', () => {
  const now = new Date('2026-12-05T12:00:00Z');
  const runs = [run('a', { spentUsd: '0.84' }), run('b', { spentUsd: '0.74' }), run('c', { spentUsd: '9', updatedAt: '2026-12-01T10:00:00Z' }), run('d')];
  const priced = runs.slice(0, 3).map(item => ({ ...item, createdAt: item.updatedAt }));
  assert.equal(todaySpend(priced, now), '$1.58');
  const tiny = { ...priced[0], spentUsd: '0.000000003' };
  assert.equal(spendCell(tiny), '$0.000000003');
  assert.equal(todaySpend([...priced, tiny], now), '$1.580000003');
  assert.equal(todaySpend(runs, now), 'Unknown');
  assert.equal(todaySpend([run('d', { spentUsd: '2', createdAt: '2026-12-04T11:00:00Z' })], now), 'Unknown');
  assert.equal(spendCell(run('local', { spentUsd: null, budgetUsd: 0 })), 'Unknown');
});

test('Native totals count only accepted runs this week, with pending decisions taking priority', () => {
  const accepted = { state: 'completed', endReason: 'accepted' };
  const pending = run('waiting', { pendingApprovals: 2 });
  const rows = [pending, run('live'), run('done', accepted), run('earlier', { ...accepted, updatedAt: '2026-11-26T09:00:00Z' }),
    run('ended', { state: 'completed', endReason: 'budget' })];
  assert.deepEqual(nativeStats(rows, new Date('2026-12-05T12:00:00Z')), { needs: 1, working: 1, done: 1, spent: 'Unknown' });
  assert.equal(stepLabel(pending), '2 approvals waiting');
  assert.equal(stepLabel(rows[2]), 'Accepted by you');
});

test('the message bar names the agent for an approval and shows errors for failed runs', () => {
  const waiting = run('w', { state: 'awaiting_approval', pendingApprovals: 1, agents: [{ agentId: 'lead', name: 'Lead' }] });
  const ask = (kind, extra) => messageFor(waiting, { agentId: 'lead', kind, detail: 'The first write in this run.', ...extra });
  assert.deepEqual(ask('write', { files: ['Sales.cs', 'SalesChecks.cs'] }),
    { kind: 'approval', who: 'Lead', title: 'Lead wants to write 2 files.', detail: 'Sales.cs and SalesChecks.cs' });
  assert.deepEqual([ask('write', { files: ['a', 'b', 'c'] }).detail, ask('write', { files: ['a'] }).title], ['a, b and c', 'Lead wants to write 1 file.']);
  assert.deepEqual(ask('command', { detail: 'npm test', files: null }), { kind: 'approval', who: 'Lead', title: 'Lead wants to run a command.', detail: 'npm test' });
  assert.deepEqual(['write', 'spawn', 'budget', 'every_step', 'ask_human'].map(kind => ask(kind).title), ['Lead wants to write files.',
    'Lead wants to start a subagent.', 'Lead wants to go past the budget.', 'Lead wants to take the next step.', 'Lead has a question for you.']);
  assert.equal(messageFor(waiting, { agentId: 'lead', detail: 'Send the packet' }).title, 'Lead is waiting for you');
  assert.deepEqual(allowedMessage('Lead'), { kind: 'done', title: 'Allowed.', detail: 'Lead has your approval.' });
  assert.equal(ask('command', { detail: 'rm -rf build', files: ['build'] }).detail, 'rm -rf build', 'a command is never replaced by its files');
  const open = ask('write', { files: ['a'] }), allowed = { approvalId: 'one', who: 'Lead' };
  assert.equal(barMessage(open, { approvalId: 'one' }, null).kind, 'approval');
  assert.equal(barMessage(open, { approvalId: 'one' }, allowed).kind, 'done', 'the answered approval, still listed');
  assert.equal(barMessage(null, null, allowed).kind, 'done', 'nothing left to answer');
  assert.equal(barMessage(open, { approvalId: 'two' }, allowed).kind, 'approval', 'a new approval wins');
  assert.equal(barMessage(open, null, allowed).kind, 'approval', 'an approval that has not loaded is not hidden');
  assert.equal(barMessage({ kind: 'error' }, null, allowed).kind, 'error');
  assert.equal(barMessage(null, null, null), null, 'dismissed');
  assert.equal(messageFor(run('ok'), null), null);
  assert.equal(messageFor(run('f', { state: 'failed' }), null).kind, 'error');
});
