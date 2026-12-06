import { startSection } from './settings-model.mjs';
const sections = ['home', 'runs', 'review', 'crews', 'agents', 'connections', 'settings'];
const panels = ['Trace', 'Checks', 'Events', 'Output'];
export const runTabs = ['thread', 'diff', 'ledger', 'inspector'];
const pairs = ['diff', 'ledger'];
const validRun = id => typeof id === 'string' && id.length > 0 && id !== 'welcome';
const newRun = runId => ({ runId, tab: 'thread', split: false, pair: 'diff' });

// Each open run keeps its sub-tab, whether Thread is split beside Diff or Ledger, and the last deep-link target.
function restoreRun(item) {
  const run = { ...newRun(item.runId), tab: runTabs.includes(item.tab) ? item.tab : 'thread', split: item.split === true,
    pair: pairs.includes(item.pair) ? item.pair : 'diff' };
  if (typeof item.diffPath === 'string' && item.diffPath) {
    run.diffPath = item.diffPath;
    // A string names one revision; null keeps an approval link that cited none, so it still reads as unavailable.
    if (typeof item.diffProposal === 'string' || item.diffProposal === null) run.diffProposal = item.diffProposal;
    if (typeof item.diffProposal === 'string' && Number.isSafeInteger(item.diffSeq) && item.diffSeq > 0) run.diffSeq = item.diffSeq;
  }
  if (Number.isSafeInteger(item.spanSeq) && item.spanSeq > 0) run.spanSeq = item.spanSeq;
  if (typeof item.spanId === 'string' && item.spanId) run.spanId = item.spanId;
  return run;
}

// `startView` is the start-up setting: a section name opens that section, 'last' keeps the saved one.
export function restoreNavigation(text, startView = 'last') {
  const initial = { version: 1, section: 'runs', openRuns: [], activeRunId: null, panelTab: 'Trace' };
  let saved;
  try { saved = JSON.parse(text); } catch { return { ...initial, section: startSection(startView, initial.section) }; }
  if (saved?.version !== 1) return { ...initial, section: startSection(startView, initial.section) };
  const seen = new Set();
  const openRuns = [];
  for (const item of Array.isArray(saved.openRuns) ? saved.openRuns : []) {
    if (!validRun(item?.runId) || seen.has(item.runId)) continue;
    seen.add(item.runId);
    openRuns.push(restoreRun(item));
  }
  return { ...initial, openRuns,
    activeRunId: seen.has(saved.activeRunId) ? saved.activeRunId : null,
    section: startSection(startView, sections.includes(saved.section) ? saved.section : initial.section),
    panelTab: panels.includes(saved.panelTab) ? saved.panelTab : initial.panelTab };
}

function updateActive(state, change) {
  if (!state.activeRunId) return state;
  return { ...state, openRuns: state.openRuns.map(run => run.runId === state.activeRunId ? change(run) : run) };
}

export function navigate(state, action) {
  const { runId } = action;
  switch (action.type) {
    case 'openRun': {
      if (!validRun(runId)) return state;
      const existing = state.openRuns.some(run => run.runId === runId);
      return { ...state, section: 'runs', activeRunId: runId, openRuns: existing ? state.openRuns : [...state.openRuns, newRun(runId)] };
    }
    case 'closeRun': {
      const index = state.openRuns.findIndex(run => run.runId === runId);
      if (index < 0) return state;
      const openRuns = state.openRuns.filter(run => run.runId !== runId);
      const neighbor = openRuns[index] || openRuns[index - 1];
      return { ...state, openRuns, activeRunId: state.activeRunId === runId ? neighbor?.runId ?? null : state.activeRunId };
    }
    case 'welcome': return { ...state, section: 'runs', activeRunId: null };
    case 'selectTab':
      if (!runTabs.includes(action.tab)) return state;
      return updateActive(state, run => {
        const next = { ...run, tab: action.tab, pair: pairs.includes(action.tab) ? action.tab : run.pair };
        if (typeof action.diffPath === 'string') {
          next.diffPath = action.diffPath;
          if (typeof action.diffProposal === 'string' || action.diffProposal === null) next.diffProposal = action.diffProposal;
          else delete next.diffProposal;
          // An approval link also pins the journal position of its request, so later updates to the proposal are not shown.
          if (typeof action.diffProposal === 'string' && Number.isSafeInteger(action.diffSeq) && action.diffSeq > 0) next.diffSeq = action.diffSeq;
          else delete next.diffSeq;
        }
        // A link names a span by its id (bottom panel) or by an event in it (thread handoff); the newer link wins.
        if (Number.isSafeInteger(action.spanSeq)) { next.spanSeq = action.spanSeq; delete next.spanId; }
        if (typeof action.spanId === 'string' && action.spanId) { next.spanId = action.spanId; delete next.spanSeq; }
        // Only the link that names a Ledger section scrolls to it; opening the tab any other way does not.
        if (typeof action.ledgerSection === 'string') next.ledgerSection = action.ledgerSection; else delete next.ledgerSection;
        return next;
      });
    case 'cycleTab':
      return updateActive(state, run => {
        const tab = runTabs[(runTabs.indexOf(run.tab) + action.delta + runTabs.length) % runTabs.length];
        return { ...run, tab, pair: pairs.includes(tab) ? tab : run.pair };
      });
    case 'toggleSplit': return updateActive(state, run => ({ ...run, split: !run.split }));
    case 'selectPanel': return panels.includes(action.panelTab) ? { ...state, panelTab: action.panelTab } : state;
    case 'setSection': return sections.includes(action.section) ? { ...state, section: action.section } : state;
    default: return state;
  }
}
