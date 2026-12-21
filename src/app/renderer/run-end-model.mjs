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
  const canRaise = run.endReason === 'budget' ? run.maxTokens > 0 : (run.maxRounds || 1) < MAX_ROUNDS;
  const actions = found.actions.filter(name => name !== 'raise' || canRaise);
  return { ...found, actions, text: (run.endDetail || '') + next };
}

export const runStateOf = run => ending(run) || runState(run.state);

// The run header offers only what the run can do now (UI-39), so no control is shown disabled.
// Keyed on the run state, the same word the header's status shows beside these actions.
export const headerActions = run => finished.has(run.state) ? ['export']
  : run.state === 'awaiting_approval' ? ['approval', 'stop']
  : run.state === 'running' ? ['pause', 'stop'] : run.state === 'paused' ? ['resume', 'stop'] : ['stop'];

// The stop confirm's way out names what keeps happening (QA-12): a paused run stays paused, so it never reads Keep running.
export const stopConfirm = run => ({ stop: 'Confirm stop', keep: run.state === 'paused' ? 'Keep paused' : 'Keep running' });

// toFixed keeps the dollar amount in plain decimal form; String() would write tiny values as 2e-7, which the protocol rejects.
const usd = value => (Number(value || 0) * 2).toFixed(9).replace(/(\.\d*?)0+$/, '$1').replace(/\.$/, '');
const doubled = run => ({ maxTokens: Math.min(Number.MAX_SAFE_INTEGER, run.maxTokens * 2), maxUsd: usd(run.budgetUsd) });

export const rerunSeed = (run, raise) => ({ goal: run.goal,
  workspace: run.workspace === 'rolecrew:text-only' ? '' : run.workspace || '', crew: run.crewFile || '',
  rounds: raise && run.endReason !== 'budget' ? Math.min(MAX_ROUNDS, (run.maxRounds || 1) * 2) : undefined,
  budget: raise && run.endReason === 'budget' && run.maxTokens > 0 ? doubled(run) : undefined });
