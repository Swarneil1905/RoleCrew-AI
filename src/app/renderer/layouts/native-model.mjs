import { crewDisplay, isSingleAgent } from '../names.mjs';
import { runSpendLabel, summarySpendLabel } from '../ledger-model.mjs';
import { ageSince } from '../sidebar-model.mjs';
import { ending } from '../run-end-model.mjs';

const finished = new Set(['completed', 'failed', 'cancelled']);
// A completed run reaches these words only when it was recorded before end reasons existed, so it reads Ended, not Done (QA-08).
const statusText = { planned: 'Planned', running: 'Working', awaiting_approval: 'Waiting for you', paused: 'Paused',
  needs_reconciliation: 'Needs reconciliation', completed: 'Ended', failed: 'Failed', cancelled: 'Stopped' };
// Tone drives the dot and the status text colour. Tokens only, so light and dark both work.
const tones = { awaiting_approval: 'waiting', needs_reconciliation: 'waiting', failed: 'danger', running: 'working', planned: 'working',
  paused: 'muted', completed: 'muted', cancelled: 'muted' };

export const columns = [['status', 'Status'], ['goal', 'Run'], ['crew', 'Crew'], ['step', 'Step'], ['spend', 'Spend'], ['updated', 'Updated']];

// A run's title: the first non-blank line of its goal, in sentence case, at most 80 characters.
// A first word that already has a capital inside it (iPhone, macOS) is left alone.
export function runTitle(goal) {
  const line = (goal || '').split('\n').map(text => text.trim()).find(Boolean) || '';
  const cased = /^\S+[A-Z]/.test(line) ? line : line.charAt(0).toUpperCase() + line.slice(1);
  const letters = Array.from(cased); // code points, so an emoji is never cut in half
  return letters.length > 80 ? letters.slice(0, 79).join('').trimEnd() + '…' : cased;
}
export const firstLine = run => runTitle(run.goal);
export const tone = run => run.pendingApprovals > 0 ? 'waiting' : ending(run)?.tone || tones[run.state] || 'muted';
export const statusLabel = run => run.pendingApprovals > 0 && run.state !== 'awaiting_approval' ? 'Waiting for you'
  : ending(run)?.label || statusText[run.state] || 'Status unknown';
export const crewLabel = run => crewDisplay(run);
export const stepLabel = run => run.stepLabel || (finished.has(run.state) ? ending(run)?.label || statusText[run.state] : '');
export const spendCell = run => run.spentUsd == null && Number(run.budgetUsd) !== 0 ? '—' : runSpendLabel(run);
export const updatedCell = (run, now) => ageSince(run.updatedAt, now);

const keyOf = {
  status: run => statusLabel(run), goal: run => firstLine(run).toLowerCase(), crew: run => crewLabel(run).toLowerCase(),
  step: run => stepLabel(run), spend: run => Number(run.spentUsd ?? -1), updated: run => Date.parse(run.updatedAt) || 0
};

// Stable sort so equal rows keep the order the core listed them in.
export function sortRuns(runs, key, direction) {
  const get = keyOf[key] || keyOf.updated;
  const sign = direction === 'asc' ? 1 : -1;
  return runs.map((run, index) => [run, index]).sort(([a, i], [b, j]) => {
    const x = get(a), y = get(b);
    return (x < y ? -1 : x > y ? 1 : 0) * sign || i - j;
  }).map(([run]) => run);
}

export function todaySpend(runs, now = new Date()) {
  const day = value => { const d = new Date(value); return Number.isNaN(+d) ? '' : d.getFullYear() + '-' + d.getMonth() + '-' + d.getDate(); };
  const today = day(now);
  const priced = runs.filter(run => run.spentUsd != null && day(run.updatedAt) === today);
  return priced.length ? summarySpendLabel(priced.reduce((sum, run) => sum + Number(run.spentUsd), 0).toFixed(4)) : null;
}

// The line under the run title: crew and when it started.
export function nativeMeta(run) {
  const at = new Date(run.createdAt);
  const time = Number.isNaN(+at) ? '' : ' · started ' + at.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
  return crewLabel(run) + (isSingleAgent(run) ? '' : ' crew') + time;
}

const asks = new Map([['command', 'wants to run a command.'], ['spawn', 'wants to start a subagent.'], ['budget', 'wants to go past the budget.'],
  ['every_step', 'wants to take the next step.'], ['ask_human', 'has a question for you.']]);
// Only a write is described by its files, every one named because Allow writes them. A command keeps its own text, so Allow never runs one unseen.
const listed = files => files.length > 1 ? files.slice(0, -1).join(', ') + ' and ' + files.at(-1) : files[0];

export const allowedMessage = who => ({ kind: 'done', title: 'Allowed.', detail: who + ' has your approval.' });

// What the bar shows. The confirmation replaces only the approval it answered, or nothing at all. An approval that has not loaded, a new one
// or an error always wins, so a request is never hidden behind "Allowed."
export const barMessage = (open, item, allowed) => allowed && (!open || (open.kind === 'approval' && item?.approvalId === allowed.approvalId))
  ? allowedMessage(allowed.who) : open;

// A pending approval row in the bar above the detail: who asks and what, in the owner's words.
export function messageFor(run, approval) {
  if (run.state === 'failed') return { kind: 'error', title: 'This run failed.', detail: 'Review its recorded events in Trace.' };
  if (run.state === 'needs_reconciliation') return { kind: 'error', title: 'This run needs reconciliation.', detail: 'Review its recorded events in Trace.' };
  if (!approval && !(run.pendingApprovals > 0) && run.state !== 'awaiting_approval') return null;
  const who = run.agents?.find(agent => agent.agentId === approval?.agentId)?.name || approval?.agentId || 'An agent';
  const files = approval?.kind === 'write' ? approval.files || [] : [];
  const wants = approval?.kind === 'write'
    ? `wants to write ${files.length === 0 ? 'files' : files.length === 1 ? '1 file' : files.length + ' files'}.` : asks.get(approval?.kind);
  return { kind: 'approval', who, title: who + ' ' + (wants || 'is waiting for you'),
    detail: (files.length && listed(files)) || approval?.detail || 'Review the request in the conversation.' };
}
