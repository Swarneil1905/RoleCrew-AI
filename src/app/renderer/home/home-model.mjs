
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

const names = new Map([['analyst-debate', 'Analyst debate'], ['bug-fix', 'Bug fix'], ['writer-critic', 'Writer + critic']]);
const blurbs = new Map([['analyst-debate', 'Analysts argue a question and hand you a briefing.'],
  ['bug-fix', 'A lead, a researcher and a writer fix a bug with a test.'], ['writer-critic', 'One agent drafts, another critiques.']]);
export const templates = crewIds => crewIds.map(id => ({ id, name: names.get(id) || id, blurb: blurbs.get(id) || 'A saved crew.' }));

