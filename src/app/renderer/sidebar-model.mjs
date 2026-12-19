import { runSpendLabel } from './ledger-model.mjs';
import { ending, headerActions } from './run-end-model.mjs';

const finished = new Set(['completed', 'failed', 'cancelled']);
const groupNames = ['Needs you', 'Running', 'Stopped or failed', 'Done', 'Ended'];

// QA-08: a finished run is grouped by how it ended, never by the day. Only an accepted run is Done. A run recorded before
// end reasons existed cannot say whether its goal was met, so a completed one sits under Ended. A paused run is still live.
function groupOf(run) {
  const end = ending(run);
  if (end) return end.label === 'Waiting for you' ? 'Needs you' : end.label === 'Done' ? 'Done' : 'Stopped or failed';
  if (finished.has(run.state)) return run.state === 'completed' ? 'Ended' : 'Stopped or failed';
  if (run.state === 'awaiting_approval' || run.state === 'needs_reconciliation' || run.pendingApprovals > 0) return 'Needs you';
  return 'Running';
}

// Groups in attention order; empty groups are omitted and each group lists its most recently updated run first.
export function groupRuns(runs) {
  const byGroup = new Map(groupNames.map(name => [name, []]));
  for (const run of runs) byGroup.get(groupOf(run)).push(run);
  const time = run => Date.parse(run.updatedAt) || 0;
  return groupNames.map(name => ({ name, runs: byGroup.get(name).sort((a, b) => time(b) - time(a)) })).filter(group => group.runs.length);
}

// A live run shows how long it has been going; a finished one its spend, or how long ago it ended (QA-07).
export function runMeta(run, now = new Date()) {
  if (finished.has(run.state) && (run.spentUsd != null || Number(run.budgetUsd) === 0)) return runSpendLabel(run);
  return ageSince(finished.has(run.state) ? run.updatedAt : run.createdAt || run.updatedAt, now);
}

export function ageSince(time, now = new Date()) {
  const at = Date.parse(time);
  if (!Number.isFinite(at)) return '';
  const minutes = Math.max(0, Math.floor((now - at) / 60000));
  return minutes < 1 ? 'now' : minutes < 60 ? minutes + 'm' : minutes < 1440 ? Math.floor(minutes / 60) + 'h' : Math.floor(minutes / 1440) + 'd';
}

// Agent states come from the core's turn records. An interrupted turn that may have written files waits for the owner
// to reconcile it ("uncertain"); one that cannot have written can be retried ("retryable"). Neither is idle.
const agentStates = { idle: ['Idle', 'idle'], awaiting_approval: ['Waiting for you', 'waiting'], running: ['Working', 'working'],
  active: ['Working', 'working'], thinking: ['Thinking', 'thinking'], working: ['Working', 'working'], waiting: ['Waiting for you', 'waiting'],
  blocked: ['Blocked', 'blocked'], completed: ['Done', 'done'], done: ['Done', 'done'], failed: ['Failed', 'failed'],
  uncertain: ['Needs reconciliation', 'waiting'], retryable: ['Interrupted', 'blocked'], stopped: ['Stopped', 'stopped'],
  cancelled: ['Stopped', 'stopped'] };
export function agentState(state) {
  const [label, icon] = agentStates[state] || ['State unknown', 'idle'];
  return { label, icon };
}

// Element ids must not contain whitespace, or aria-labelledby resolves nothing ("Needs you" became two id references).
export const groupId = name => 'run-group-' + name.toLowerCase().replace(/[^a-z0-9]+/g, '-');

// The same state-fitted actions as the run header, then Open Inspector. Nothing is shown disabled.
const menuLabels = { pause: 'Pause', resume: 'Resume', stop: 'Stop run…', approval: 'Open approval', export: 'Export transcript', again: 'Run again' };
// A finished run, the only kind that can export, can also run again. The menu starts it itself; the header has no button for it.
export const runMenuItems = run => [...headerActions(run).flatMap(id => id === 'export' ? [id, 'again'] : [id]).map(id => ({ id, label: menuLabels[id] })),
  { id: 'inspector', label: 'Open Inspector' }];

// One word per state (QA-06): in a run that has ended, an agent cut off mid-turn reads Stopped, like the run.
export function agentStateIn(agent, run) {
  return agentState(finished.has(run?.state) && ['retryable', 'running', 'working', 'active', 'thinking'].includes(agent.state) ? 'stopped' : agent.state);
}
