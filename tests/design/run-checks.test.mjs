import test from 'node:test';
import assert from 'node:assert/strict';
import { ThreadHistory } from '../../src/app/renderer/thread-model.mjs';
import { runChecks } from '../../src/app/renderer/run-checks.mjs';
import { navigate, restoreNavigation } from '../../src/app/renderer/navigation.js';

const at = '2026-11-28T12:00:00Z';
const agent = (seq, type, payload, id = 'lead') => ({ seq, at, type, payload, actor: { kind: 'agent', id } });
const status = checks => Object.fromEntries(checks.map(check => [check.id, check.status]));

test('run checks pass, warn and fail from the run summary and its recorded history', () => {
  const history = new ThreadHistory();
  const run = { budgetUsd: '5.00', spentUsd: '0.84' };
  assert.deepEqual(status(runChecks({ run, history, connected: true })), { writer: 'pass', budget: 'pass', review: 'pass', stall: 'pass', core: 'pass' });
  history.append([agent(1, 'rolecrew.workspace.lease_granted', { agentId: 'lead', branch: 'rolecrew/r/lead' }),
    agent(2, 'rolecrew.workspace.diff_updated', { proposalId: 't/p', state: 'proposed', added: 1, removed: 0, files: [{ path: 'a', added: 1, removed: 0 }] })]);
  let checks = runChecks({ run: { budgetUsd: '1.00', spentUsd: '0.95' }, history, connected: false });
  assert.deepEqual(status(checks), { writer: 'pass', budget: 'warn', review: 'warn', stall: 'pass', core: 'fail' });
  assert.equal(checks.find(check => check.id === 'writer').detail, 'only lead holds write');
  assert.equal(checks.find(check => check.id === 'review').title, 'Reviewer has not run yet');
  assert.ok(checks.every(check => check.status === 'pass' || check.fix), 'every warning and failure says how to fix it');
  history.append([agent(3, 'rolecrew.workspace.lease_granted', { agentId: 'coder', branch: 'rolecrew/r/lead' }, 'coder'),
    agent(4, 'rolecrew.artifact.recorded', { artifactId: 'r1', kind: 'review', blobHash: 'h' }, 'reviewer'),
    { seq: 5, at, type: 'rolecrew.ledger.updated', actor: { kind: 'system', id: 'rolecrew' },
      payload: { section: 'progress', op: 'set', value: JSON.stringify({ steps: [], stallCount: 2, replans: 1 }) } }]);
  checks = runChecks({ run: { budgetUsd: '1.00', spentUsd: '1.00' }, history, connected: true });
  assert.deepEqual(status(checks), { writer: 'fail', budget: 'fail', review: 'pass', stall: 'warn', core: 'pass' });
  assert.match(checks.find(check => check.id === 'stall').detail, /2 of 3 after a re-plan/);
  assert.deepEqual(status(runChecks({ run: { budgetUsd: '1.00', spentUsd: null }, history, connected: true })).budget, 'warn');
  assert.deepEqual(status(runChecks({ run: { budgetUsd: '0', spentUsd: '0' }, history, connected: true })).budget, 'pass');
});

test('the history keeps a compact index of every event for the Events panel', () => {
  const history = new ThreadHistory();
  const events = Array.from({ length: 10000 }, (_, i) => agent(i + 1, 'rolecrew.agent.state_changed', { agentId: 'lead', state: 'working' }));
  history.append(events);
  history.append(events.slice(0, 10));
  assert.equal(history.events.length, 10000, 'replayed events are not indexed twice');
  assert.deepEqual(history.events[0], { seq: 1, at, type: 'rolecrew.agent.state_changed', actor: 'lead' });
});

test('an Inspector link names an exact span, survives a restart and replaces a link by event', () => {
  let state = navigate(restoreNavigation('null'), { type: 'openRun', runId: 'r' });
  state = navigate(state, { type: 'selectTab', tab: 'inspector', spanSeq: 20 });
  state = navigate(state, { type: 'selectTab', tab: 'inspector', spanId: 'call' });
  assert.deepEqual([state.openRuns[0].spanId, 'spanSeq' in state.openRuns[0]], ['call', false]);
  assert.equal(restoreNavigation(JSON.stringify(state)).openRuns[0].spanId, 'call');
  state = navigate(state, { type: 'selectTab', tab: 'inspector', spanSeq: 21 });
  assert.deepEqual([state.openRuns[0].spanSeq, 'spanId' in state.openRuns[0]], [21, false]);
});

