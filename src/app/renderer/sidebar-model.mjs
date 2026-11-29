import { summarySpendLabel } from './ledger-model.mjs';

const finished = new Set(['completed', 'failed', 'cancelled']);
const groupNames = ['Needs you', 'Running', 'Paused', 'Done today', 'Earlier'];
const sameDay = (a, b) => a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate();

function groupOf(run, now) {
  if (finished.has(run.state)) return sameDay(new Date(run.updatedAt), now) ? 'Done today' : 'Earlier';
  if (run.state === 'awaiting_approval' || run.state === 'needs_reconciliation' || run.pendingApprovals > 0) return 'Needs you';
  return run.state === 'paused' ? 'Paused' : 'Running';
}

// Groups in attention order; empty groups are omitted and each group lists its most recently updated run first.
export function groupRuns(runs, now = new Date()) {
  const byGroup = new Map(groupNames.map(name => [name, []]));
  for (const run of runs) byGroup.get(groupOf(run, now)).push(run);
  const time = run => Date.parse(run.updatedAt) || 0;
  return groupNames.map(name => ({ name, runs: byGroup.get(name).sort((a, b) => time(b) - time(a)) })).filter(group => group.runs.length);
}

export function runMeta(run, now = new Date()) {
  if (finished.has(run.state) && run.spentUsd != null) return summarySpendLabel(run.spentUsd);
  const updated = Date.parse(run.updatedAt);
  if (!Number.isFinite(updated)) return '';
  const minutes = Math.max(0, Math.floor((now - updated) / 60000));
  return minutes < 1 ? 'now' : minutes < 60 ? minutes + 'm' : minutes < 1440 ? Math.floor(minutes / 60) + 'h' : Math.floor(minutes / 1440) + 'd';
}

const agentStates = { awaiting_approval: ['Waiting for you', 'waiting'], running: ['Working', 'working'], active: ['Working', 'working'],
  thinking: ['Thinking', 'thinking'], blocked: ['Blocked', 'blocked'], completed: ['Done', 'done'], done: ['Done', 'done'], failed: ['Failed', 'failed'] };
export function agentState(state) {
  const [label, icon] = agentStates[state] || ['Idle', 'idle'];
  return { label, icon };
}

export function runMenuItems(run) {
  const paused = run.state === 'paused';
  return [
    { id: 'pause', label: paused ? 'Resume' : 'Pause', disabled: run.state !== 'running' && !paused },
    { id: 'stop', label: 'Stop run…', disabled: finished.has(run.state) },
    { id: 'inspector', label: 'Open Inspector' },
    { id: 'export', label: 'Export transcript' }
  ];
}
