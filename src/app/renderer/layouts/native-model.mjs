import { crewDisplay, isSingleAgent } from '../names.mjs';
import { crewName } from '../newrun/new-run-model.mjs';
import { spendLabel, summarySpendLabel, usdUnits } from '../ledger-model.mjs';
import { ageSince } from '../sidebar-model.mjs';
import { ending } from '../run-end-model.mjs';

const finished = new Set(['completed', 'failed', 'cancelled']);
// A completed run reaches these words only when it was recorded before end reasons existed, so it reads Ended, not Done (QA-08).
const statusText = { planned: 'Planned', running: 'Working', awaiting_approval: 'Needs you', paused: 'Paused',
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
export const statusLabel = run => run.pendingApprovals > 0 ? 'Needs you'
  : ending(run)?.label || statusText[run.state] || 'Status unknown';
export const crewLabel = run => crewName(crewDisplay(run));
export const stepLabel = run => run.pendingApprovals > 0 ? run.pendingApprovals + (run.pendingApprovals === 1 ? ' approval waiting' : ' approvals waiting')
  : ending(run)?.label === 'Done' ? 'Accepted by you' : run.stepLabel || (finished.has(run.state) ? ending(run)?.label || statusText[run.state] : '');
const known = usd => /^\d+(\.\d{1,9})?$/.test(usd);
export const spendCell = run => known(run.spentUsd) ? summarySpendLabel(String(run.spentUsd)) : 'Unknown';
export const updatedCell = (run, now) => ageSince(run.updatedAt, now)
  .replace(/m$/, ' min').replace(/h$/, ' hr').replace(/^(\d+)d$/, (_, d) => d + (d === '1' ? ' day' : ' days'));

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
  const start = new Date(now).setHours(0, 0, 0, 0);
  const today = runs.filter(run => Date.parse(run.updatedAt) >= start && Date.parse(run.updatedAt) <= now);
  // Run summaries have no per-day breakdown for a run that crossed midnight.
  if (today.some(run => !known(run.spentUsd) || (Number(run.spentUsd) !== 0 && !(Date.parse(run.createdAt) >= start)))) return 'Unknown';
  return spendLabel({ priced: 1, usd: today.reduce((sum, run) => sum + usdUnits(String(run.spentUsd)), 0n) });
}

export function nativeStats(runs, now) {
  const start = new Date(now);
  start.setHours(0, 0, 0, 0);
  start.setDate(start.getDate() - (start.getDay() + 6) % 7);
  const needs = runs.filter(run => tone(run) === 'waiting').length;
  const working = runs.filter(run => run.state === 'running' && tone(run) !== 'waiting').length;
  const done = runs.filter(run => ending(run)?.label === 'Done' && Date.parse(run.updatedAt) >= start && Date.parse(run.updatedAt) <= now).length;
  return { needs, working, done, spent: todaySpend(runs, now) };
}

// The line under the run title: crew and when it started.
export function nativeMeta(run) {
  const at = new Date(run.createdAt);
  const time = Number.isNaN(+at) ? '' : ' · started ' + at.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });
  return crewLabel(run) + (isSingleAgent(run) || /crew$/i.test(crewLabel(run)) ? '' : ' crew') + time;
}

export async function exportListed(runs, exportOne) {
  const failed = [];
  for (const item of runs) {
    try { await exportOne(item); }
    catch { failed.push(firstLine(item)); }
  }
  return failed.length ? 'Saved ' + (runs.length - failed.length) + ' of ' + runs.length + ' transcripts. Couldn’t export ' + failed.join(', ') + '.'
    : 'Saved ' + runs.length + ' transcripts.';
}

export const readyForEdit = (item, lastSeq, error) => !item.proposalId || (!error && lastSeq >= item.seq);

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
