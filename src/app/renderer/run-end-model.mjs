import { runState } from './workbench-state.js';

const MAX_ROUNDS = 100;
const finished = new Set(['completed', 'failed', 'cancelled']);
// How a finished run ended. Only an accepted run is Done; a crew that says it is finished waits for the owner.
// Plain Run again sits under the thread (Composer), so the ending offers only a raised limit.
const endings = {
  crew_finished: { label: 'Waiting for you', icon: 'waiting', tone: 'waiting', actions: ['accept'] },
  accepted: { label: 'Done', icon: 'done', tone: 'done', actions: [] },
  owner_stopped: { label: 'Stopped', icon: 'stopped', tone: 'muted', actions: [] },
  round_limit: { label: 'Stopped', icon: 'stopped', tone: 'muted', actions: ['raise'] },
  budget: { label: 'Stopped', icon: 'stopped', tone: 'muted', actions: ['raise'] },
  stalled: { label: 'Stopped', icon: 'stopped', tone: 'muted', actions: [] },
  failed: { label: 'Failed', icon: 'failed', tone: 'danger', actions: [] }
};

// Null while the run is live, and for runs recorded before end reasons existed (they keep their state word).
export function ending(run) {
  const found = endings[run.endReason];
  if (!found || !finished.has(run.state)) return null;
  const next = run.endReason === 'crew_finished' ? ' Accept it to mark the run Done, or run it again.' : '';
  // A budget stop can be raised only when the run recorded its token budget; older runs did not.
  const canRaise = run.endReason === 'budget' ? run.maxTokens > 0 && run.maxTokens < Number.MAX_SAFE_INTEGER : (run.maxRounds || 1) < MAX_ROUNDS;
  const actions = found.actions.filter(name => name !== 'raise' || canRaise);
  if (run.appliedChanges > 0 && run.endReason !== 'accepted' && run.endReason !== 'crew_finished') actions.unshift('keep');
  return { ...found, actions, text: (run.endDetail || '') + next };
}

// Only offer a command for an actual writer branch belonging to this run. Never interpolate
// a workspace path, free-form message, or an arbitrary ref into a shell command.
export function mergeCommands(run) {
  if (run.endReason !== 'accepted' || run.plainFolder || !run.appliedChanges) return [];
  return (run.appliedBranches || []).filter(branch =>
    /^rolecrew\/[a-zA-Z0-9_-]+\/[a-zA-Z0-9_.-]+$/.test(branch) &&
    branch.startsWith('rolecrew/' + run.runId + '/') && !branch.includes('..') && !branch.endsWith('.'))
    .map(branch => ({ branch, command: 'git merge -- ' + branch }));
}

export const runStateOf = run => ending(run) || runState(run.state);

// The run header offers only what the run can do now (UI-39), so no control is shown disabled.
// Keyed on the run state, the same word the header's status shows beside these actions.
export const headerActions = run => finished.has(run.state) ? ['export']
  : run.state === 'awaiting_approval' ? ['approval', 'stop']
  : run.state === 'running' ? ['pause', 'stop'] : run.state === 'paused' ? ['resume', 'stop'] : ['stop'];

// The stop confirm's way out names what keeps happening (QA-12): a paused run stays paused, so it never reads Keep running.
export const stopConfirm = run => ({ stop: 'Confirm stop', keep: run.state === 'paused' ? 'Keep paused' : 'Keep running' });

// The protocol allows 18 whole digits and 9 decimal places. Keep all of them when doubling.
function usd(value) {
  const [whole, fraction = ''] = String(value || '0').split('.');
  const doubled = BigInt(whole + fraction.padEnd(9, '0')) * 2n;
  const digits = doubled.toString().padStart(10, '0');
  if (digits.length > 27) return '999999999999999999.999999999';
  return (digits.slice(0, -9) + '.' + digits.slice(-9)).replace(/\.?0+$/, '');
}
const doubled = run => ({ maxTokens: Math.min(Number.MAX_SAFE_INTEGER, run.maxTokens * 2), maxUsd: usd(run.budgetUsd) });

export const rerunSeed = (run, raise) => ({ goal: run.goal,
  workspace: run.workspace === 'rolecrew:text-only' ? '' : run.workspace || '', crew: run.crewFile || '',
  rounds: raise && run.endReason !== 'budget' ? Math.min(MAX_ROUNDS, (run.maxRounds || 1) * 2) : undefined,
  ...(raise && run.endReason === 'budget' && run.maxTokens > 0
    ? { budget: doubled(run), raiseBudgetFromRunId: run.runId } : { budget: undefined }) });
