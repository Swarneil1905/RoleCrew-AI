import { stallLimit, summarySpendLabel } from './ledger-model.mjs';

// The run checks shown in the bottom panel and the Inspector footer. One function, so both views always agree.
// Inputs: the run summary from runs.list, the run's recorded history (ThreadHistory) and the core connection.
// Each check is { id, title, status: 'pass' | 'warn' | 'fail' | 'notyet', detail, fix? }. 'notyet' means nothing to judge so far.
export function runChecks({ run, history, connected }) {
  return [writerCheck(history, run), budgetCheck(run), reviewCheck(history), stallCheck(history), coreCheck(connected)];
}

function writerCheck(history, run) {
  // Active workspace leases: lease_granted adds an agent's branch, lease_released removes it.
  const byBranch = new Map();
  for (const [agent, branch] of history.branches) byBranch.set(branch, [...(byBranch.get(branch) || []), agent]);
  const shared = [...byBranch].find(([, agents]) => agents.length > 1);
  if (shared) return { id: 'writer', title: 'Single writer per worktree', status: 'fail',
    detail: shared[1].join(' and ') + ' both hold ' + shared[0], fix: 'Stop the run and give each writer its own worktree.' };
  const writers = [...history.branches.keys()];
  if (writers.length) return { id: 'writer', title: 'Single writer per worktree', status: 'pass', detail: 'only ' + writers.join(', ') + ' holds write' };
  // Before any branch exists, the crew definition says who may write (QA-07).
  const crewWriters = (run?.agents || []).filter(agent => agent.writes).map(agent => agent.name || agent.agentId);
  return { id: 'writer', title: 'Single writer per worktree', status: 'pass',
    detail: crewWriters.length ? 'only ' + crewWriters.join(', ') + ' can write' : 'No agent in this crew can write' };
}

function budgetCheck(run) {
  const title = 'Budget under limit';
  if (run.budgetUsd != null && Number(run.budgetUsd) === 0 && Number(run.spentUsd ?? 0) === 0)
    return { id: 'budget', title, status: 'pass', detail: 'Local run, no charge' };
  if (run.budgetUsd == null) return { id: 'budget', title, status: 'warn', detail: 'No budget recorded', fix: 'Set a budget when you start a run.' };
  if (run.spentUsd == null) return { id: 'budget', title, status: 'warn', detail: 'Price unknown for some usage',
    fix: 'Check the Ledger spend section for unpriced usage.' };
  const spent = Number(run.spentUsd), limit = Number(run.budgetUsd);
  const detail = summarySpendLabel(run.spentUsd) + ' of ' + summarySpendLabel(run.budgetUsd);
  if (limit === 0) return spent === 0 ? { id: 'budget', title, status: 'pass', detail: 'Local run, no charge' }
    : { id: 'budget', title, status: 'fail', detail, fix: 'This run has no paid budget. Stop it or start one with a budget.' };
  if (spent >= limit) return { id: 'budget', title, status: 'fail', detail, fix: 'Stop the run or start a new one with a higher budget.' };
  if (spent >= limit * 0.9) return { id: 'budget', title, status: 'warn', detail, fix: 'The run stops when it reaches the limit.' };
  return { id: 'budget', title, status: 'pass', detail };
}

function reviewCheck(history) {
  const title = 'Reviewer ran before accept';
  const reviewed = [...history.artifacts.values()].some(artifact => artifact.kind === 'review');
  const toAccept = [...history.diffs.values()].some(diff => diff.state === 'proposed' || diff.state === 'applied')
    || history.rows.some(row => row.pending && ['write', 'command'].includes(row.request?.kind));
  if (reviewed) return { id: 'review', title, status: 'pass', detail: 'A review is recorded' };
  if (!toAccept) return { id: 'review', title, status: 'notyet', detail: 'Nothing to review yet' };
  return { id: 'review', title: 'Reviewer has not run', status: 'warn', detail: 'required before you can accept',
    fix: 'Ask the reviewer to check the changes before you approve.' };
}

function stallCheck(history) {
  const stalls = history.ledger.stalls;
  if (!stalls) return { id: 'stall', title: 'No loop or stall', status: 'pass', detail: 'progress on every round' };
  return { id: 'stall', title: 'Rounds without progress', status: stalls >= stallLimit - 1 ? 'warn' : 'pass',
    detail: stalls + ' of ' + stallLimit + (history.ledger.replans ? ' after a re-plan' : ''),
    fix: history.ledger.replans ? 'At ' + stallLimit + ' the run asks you.' : 'At ' + stallLimit + ' the lead re-plans.' };
}

function coreCheck(connected) {
  return connected ? { id: 'core', title: 'Core connection', status: 'pass', detail: 'Local core connected' }
    : { id: 'core', title: 'Core connection', status: 'fail', detail: 'The local core is not responding', fix: 'Retry the connection.' };
}
