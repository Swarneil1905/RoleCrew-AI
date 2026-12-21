import { isSingleAgent } from './names.mjs';
import { runStateOf } from './run-end-model.mjs';

// The v0.3 run header (RD-05): "Bug fix crew · started 06:00 · Warehouse", a state chip, then the run's actions.

// A crew file names crews by slug (bug-fix); the header reads it as words and says it is a crew once.
export function crewTitle(run) {
  if (isSingleAgent(run)) return 'Single agent';
  const name = String(run.crewName || run.crewId || '').replace(/^crew:/, '').replace(/[-_]+/g, ' ').trim();
  if (!name) return 'Crew';
  const words = name.charAt(0).toUpperCase() + name.slice(1);
  return /\bcrew$/i.test(words) ? words : words + ' crew';
}

// Hours and minutes in the viewer's own clock, 24-hour, as on the canvas.
export function clockTime(value) {
  const at = new Date(value);
  return Number.isNaN(at.getTime()) ? '' : at.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });
}
export const startedAt = run => clockTime(run.createdAt);

// The folder the run works in, by its last path part.
export const workspaceName = run => run.workspace === 'rolecrew:text-only' ? 'No folder'
  : String(run.workspace || '').replace(/[\\/]+$/, '').split(/[\\/]/).pop() || '';

export function headerMeta(run) {
  const started = startedAt(run);
  return [crewTitle(run), started && 'started ' + started].filter(Boolean).join(' · ');
}

const tones = { waiting: 'waiting', working: 'accent', done: 'success', failed: 'danger' };
export function stateChip(run) {
  const { label, icon } = runStateOf(run);
  return { label, tone: tones[icon] || 'neutral' };
}

// The Plan tab's count: steps done of the plan the run's ledger holds; none until there is a plan.
export function planCount(ledger) {
  const plan = ledger?.plan || [];
  if (!plan.length) return null;
  return `${plan.filter(item => ledger.statuses?.get(item.id) === 'done').length} of ${plan.length}`;
}
