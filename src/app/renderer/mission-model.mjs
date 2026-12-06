import { agentState } from './sidebar-model.mjs';
import { crewLabel, firstLine, stepLabel, statusLabel, tone, todaySpend } from './layouts/native-model.mjs';

const ended = new Set(['completed', 'failed', 'cancelled']);
export const isLive = run => !ended.has(run.state);
export const isWaiting = run => run.pendingApprovals > 0 || run.state === 'awaiting_approval';
// A run is stalled when it stopped mid-write or an agent was interrupted and nobody has resumed it.
export const isStalled = run => run.state === 'needs_reconciliation' || (run.agents || []).some(a => a.state === 'retryable' || a.state === 'uncertain');

export function summary(runs, now = new Date()) {
  const live = runs.filter(isLive);
  return { active: live.filter(run => run.state === 'running').length, waiting: live.filter(isWaiting).length,
    stalled: live.filter(isStalled).length, spent: todaySpend(runs, now) };
}

export const groups = runs => runs.filter(isLive).map(run => ({ run, title: firstLine(run), meta: [crewLabel(run), stepLabel(run)].filter(Boolean).join(' · '),
  cards: (run.agents || []).map(agent => ({ ...agent, status: agentState(agent.state),
    line: agent.writes ? 'Can change files in this run’s worktree.' : 'Reads only. It cannot change files.' })) }));

// Only what the core records: approvals, stalled runs and budget use. Nothing here is guessed.
export function attention(runs) {
  const items = [];
  for (const run of runs.filter(isLive)) {
    const name = firstLine(run);
    if (isWaiting(run)) items.push({ key: run.runId + 'a', kind: 'Approval', tone: 'waiting', run,
      text: `${name} is waiting for your decision${run.pendingApprovals > 1 ? ` (${run.pendingApprovals} items)` : ''}.`, action: 'Review', tab: 'thread' });
    if (isStalled(run)) items.push({ key: run.runId + 's', kind: 'Stalled', tone: 'danger', run,
      text: `${name} stopped before it finished. Choose how to continue.`, action: 'Open run', tab: 'thread' });
    const used = Number(run.spentUsd) / Number(run.budgetUsd);
    if (run.spentUsd != null && Number(run.budgetUsd) > 0 && used >= 0.7) items.push({ key: run.runId + 'b', kind: 'Budget', tone: 'muted', run,
      text: `${name} has used ${Math.round(used * 100)}% of its budget.`, action: 'Open run', tab: 'thread' });
  }
  return items;
}

export { statusLabel, tone };
