
// Rows the setup summary counts: the three CLI agents plus the other checks the core reports, in the core's order.
const labels = { found: 'Ready', missing: 'Not installed', needs_sign_in: 'Needs sign-in' };

export function setupSummary(checks) {
  if (!Array.isArray(checks)) return { state: 'unknown', ready: 0, total: 0, rows: [], headline: 'Checking this computer…' };
  const rows = checks.map(check => ({ name: check.name, ready: check.status === 'found', label: labels[check.status] || 'Not checked',
    detail: check.status === 'found' ? check.detail : check.fix || check.detail }));
  const ready = rows.filter(row => row.ready).length;
  const open = rows.length - ready;
  return { state: open ? 'attention' : 'ready', ready, total: rows.length, rows,
    headline: open ? `${open} of ${rows.length} setup ${open === 1 ? 'item needs' : 'items need'} attention.` : 'Everything is set up.' };
}

export const recentRuns = (runs, limit = 5) => [...runs].sort((a, b) => (Date.parse(b.updatedAt) || 0) - (Date.parse(a.updatedAt) || 0)).slice(0, limit);

import { loadCrew } from '../crew/crew-model.mjs';

const names = new Map([['analyst-debate', 'Analyst debate'], ['bug-fix', 'Bug fix'], ['writer-critic', 'Writer + critic']]);
// A template card is read from the crew file, so its description and agent count cannot drift from the crew.
export function templateCard(id, file) {
  const name = names.get(id) || id;
  try {
    const crew = loadCrew(file).toJS();
    const blurb = typeof crew.description === 'string' && crew.description ? crew.description : 'A saved crew.';
    return { id, name, blurb, agents: 1 + crew.subagents.length };
  } catch { return { id, name, blurb: 'A saved crew.', agents: 0 }; }
}
