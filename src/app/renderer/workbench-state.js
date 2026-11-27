export const defaultLayout = { version: 1, sidebarOpen: true, panelOpen: true, sidebarWidth: 260, panelHeight: 200, theme: 'system' };
const clamp = (value, min, max, fallback) => Number.isFinite(value) ? Math.min(max, Math.max(min, value)) : fallback;
export function clampLayout(layout, height = 1080) {
  return { ...defaultLayout,
    sidebarOpen: typeof layout.sidebarOpen === 'boolean' ? layout.sidebarOpen : true,
    panelOpen: typeof layout.panelOpen === 'boolean' ? layout.panelOpen : true,
    sidebarWidth: clamp(layout.sidebarWidth, 200, 420, 260),
    panelHeight: clamp(layout.panelHeight, 120, Math.max(120, height / 2), 200),
    theme: ['dark', 'light'].includes(layout.theme) ? layout.theme : 'system' };
}
export function readLayout(text) {
  try { const value = JSON.parse(text); return value?.version === 1 ? clampLayout(value) : { ...defaultLayout }; }
  catch { return { ...defaultLayout }; }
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
    needs_reconciliation: { label: 'Needs reconciliation', icon: 'waiting' }, completed: { label: 'Done', icon: 'done' },
    failed: { label: 'Failed', icon: 'failed' }, cancelled: { label: 'Stopped', icon: 'blocked' } })[state]
    || { label: 'Unknown state', icon: 'idle' };
}
