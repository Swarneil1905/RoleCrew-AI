export const defaultLayout = {
  // Workbench is dark by default; Native turns light on its first visit (selectLayout).
  version: 2, layout: 'workbench', theme: 'dark', nativeVisited: false,
  sidebarOpen: true, panelOpen: true, sidebarWidth: 260, panelHeight: 200, ledgerBeside: null
};
const clamp = (value, min, max, fallback) => Number.isFinite(value) ? Math.min(max, Math.max(min, value)) : fallback;
export function clampLayout(layout, height = 1080) {
  return { ...defaultLayout,
    layout: layout.layout === 'native' ? 'native' : 'workbench',
    nativeVisited: layout.nativeVisited === true || layout.layout === 'native',
    sidebarOpen: typeof layout.sidebarOpen === 'boolean' ? layout.sidebarOpen : true,
    panelOpen: typeof layout.panelOpen === 'boolean' ? layout.panelOpen : true,
    sidebarWidth: clamp(layout.sidebarWidth, 200, 420, 260),
    panelHeight: clamp(layout.panelHeight, 120, Math.max(120, height / 2), 200),
    theme: layout.theme === undefined ? defaultLayout.theme : ['dark', 'light'].includes(layout.theme) ? layout.theme : 'system',
    ledgerBeside: typeof layout.ledgerBeside === 'boolean' ? layout.ledgerBeside : null };
}
// The compact ledger column defaults to off below 1440px; an explicit choice wins at any width.
export const ledgerBeside = (layout, width) => layout.ledgerBeside ?? (layout.layout !== 'native' && width >= 1440);
export function readLayout(text) {
  try {
    const value = JSON.parse(text);
    if (value?.version === 1) {
      return clampLayout({ ...value, layout: value.theme === 'light' ? 'native' : 'workbench', nativeVisited: false });
    }
    return value?.version === 2 ? clampLayout(value) : { ...defaultLayout };
  }
  catch { return { ...defaultLayout }; }
}
export function selectLayout(previous, layout) {
  if (layout === previous.layout || !['workbench', 'native'].includes(layout)) return previous;
  if (layout === 'native' && !previous.nativeVisited) {
    return { ...previous, layout, theme: 'light', nativeVisited: true };
  }
  return { ...previous, layout };
}
export function closeTab(tabs, active, closing) {
  if (closing === 'welcome') return { tabs, active };
  const index = tabs.indexOf(closing);
  const next = tabs.filter(tab => tab !== closing);
  return { tabs: next, active: active === closing ? next[Math.min(index, next.length - 1)] : active };
}
export function runState(state) {
  return ({ planned: { label: 'Planned', icon: 'idle' }, running: { label: 'Running', icon: 'working' },
    awaiting_approval: { label: 'Waiting for you', icon: 'waiting' }, paused: { label: 'Paused', icon: 'idle' },
    needs_reconciliation: { label: 'Needs reconciliation', icon: 'waiting' }, completed: { label: 'Ended', icon: 'stopped' },
    failed: { label: 'Failed', icon: 'failed' }, cancelled: { label: 'Stopped', icon: 'stopped' } })[state]
    || { label: 'Unknown state', icon: 'idle' };
}
