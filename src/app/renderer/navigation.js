const sections = ['runs', 'crews', 'connections', 'settings'];
const panels = ['Trace', 'Checks', 'Events', 'Output'];
const tabs = ['thread', 'diff', 'ledger', 'inspector'];
const validRun = id => typeof id === 'string' && id.length > 0 && id !== 'welcome';

export function restoreNavigation(text) {
  const initial = { version: 1, section: 'runs', openRuns: [], activeRunId: null, panelTab: 'Trace', split: false };
  let saved;
  try { saved = JSON.parse(text); } catch { return initial; }
  if (saved?.version !== 1) return initial;
  const seen = new Set();
  const openRuns = [];
  for (const item of Array.isArray(saved.openRuns) ? saved.openRuns : []) {
    if (!validRun(item?.runId) || seen.has(item.runId)) continue;
    seen.add(item.runId);
    openRuns.push({ runId: item.runId, tab: tabs.includes(item.tab) ? item.tab : 'thread' });
  }
  return { ...initial, openRuns,
    activeRunId: seen.has(saved.activeRunId) ? saved.activeRunId : null,
    section: sections.includes(saved.section) ? saved.section : initial.section,
    panelTab: panels.includes(saved.panelTab) ? saved.panelTab : initial.panelTab,
    split: saved.split === true };
}

export function navigate(state, action) {
  const { runId } = action;
  switch (action.type) {
    case 'openRun': {
      if (!validRun(runId)) return state;
      const existing = state.openRuns.some(run => run.runId === runId);
      return { ...state, section: 'runs', activeRunId: runId,
        openRuns: existing ? state.openRuns : [...state.openRuns, { runId, tab: 'thread' }] };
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
      if (!state.activeRunId || !tabs.includes(action.tab)) return state;
      return { ...state, openRuns: state.openRuns.map(run => run.runId === state.activeRunId ? { ...run, tab: action.tab } : run) };
    case 'selectPanel': return panels.includes(action.panelTab) ? { ...state, panelTab: action.panelTab } : state;
    case 'toggleSplit': return { ...state, split: !state.split };
    case 'setSection': return sections.includes(action.section) ? { ...state, section: action.section } : state;
    default: return state;
  }
}
