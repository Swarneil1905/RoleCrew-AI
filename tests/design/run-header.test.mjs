import { test } from 'node:test';
import assert from 'node:assert/strict';
import { crewTitle, headerMeta, planCount, stateChip, startedAt, workspaceName } from '../../src/app/renderer/run-header-model.mjs';

// RD-05 part 2: the run header's meta line and state chip.
test('a crew slug reads as words and says crew once; a single agent says so', () => {
  assert.equal(crewTitle({ crewId: 'bug-fix', crewName: 'bug-fix', crewFile: 'bug-fix' }), 'Bug fix crew');
  assert.equal(crewTitle({ crewId: 'sales', crewName: 'Sales crew', crewFile: 'sales' }), 'Sales crew');
  assert.equal(crewTitle({ crewId: 'crew:analyst-debate', crewName: 'analyst_debate', crewFile: 'x' }), 'Analyst debate crew');
  assert.equal(crewTitle({ crewId: 'ollama:fixture', crewName: 'ollama:fixture' }), 'Single agent');
});

test('the meta line has the crew and the start time; the workspace is its last folder', () => {
  const run = { crewId: 'bug-fix', crewName: 'bug-fix', crewFile: 'bug-fix', createdAt: '2026-11-28T06:00:00.125Z' };
  assert.match(headerMeta(run), /^Bug fix crew · started \d\d:\d\d$/);
  assert.equal(startedAt({ createdAt: 'not a date' }), '');
  assert.equal(workspaceName({ workspace: 'C:\\work\\returns-fix\\' }), 'returns-fix');
  assert.equal(workspaceName({ workspace: 'Warehouse' }), 'Warehouse');
  assert.equal(workspaceName({}), '');
});

test('the chip uses the run state word and its tone', () => {
  assert.deepEqual(stateChip({ state: 'awaiting_approval' }), { label: 'Waiting for you', tone: 'waiting' });
  assert.deepEqual(stateChip({ state: 'running' }), { label: 'Running', tone: 'accent' });
  assert.deepEqual(stateChip({ state: 'completed', endReason: 'accepted' }), { label: 'Done', tone: 'success' });
  assert.deepEqual(stateChip({ state: 'paused' }), { label: 'Paused', tone: 'neutral' });
  assert.equal(stateChip({ state: 'failed' }).tone, 'danger', 'a failed run keeps a colour signal beside its word');
});

test('the Plan tab counts done steps of the plan, and says nothing before there is one', () => {
  const ledger = { plan: [{ id: 'a' }, { id: 'b' }, { id: 'c' }, { id: 'd' }], statuses: new Map([['a', 'done'], ['b', 'done'], ['c', 'working']]) };
  assert.equal(planCount(ledger), '2 of 4');
  assert.equal(planCount({ plan: [], statuses: new Map() }), null);
  assert.equal(planCount(undefined), null);
});
