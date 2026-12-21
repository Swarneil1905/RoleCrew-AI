// QA-13: one record of connection checks for the whole window. The status bar and Models both write their checks here
// and read them back, so they never disagree about a connection, and both can say when it was last checked.
const checks = new Map();
const listeners = new Set();
const catalogListeners = new Set();

// Drafts can stay mounted behind Models. A saved preference changes the catalog without a new provider probe.
export function onCatalogChange(listener) {
  catalogListeners.add(listener);
  return () => catalogListeners.delete(listener);
}

export function notifyCatalogChange() {
  for (const listener of catalogListeners) listener();
}

// A null result clears the check, as when a new test starts and the old answer must not stay on screen.
export function recordCheck(connectionId, result, checkedAt = new Date().toISOString()) {
  if (result == null) checks.delete(connectionId);
  else checks.set(connectionId, { ...result, checkedAt });
  for (const listener of listeners) listener(connectionId, result);
  if (result?.reachable) notifyCatalogChange();
}

export const chatModels = models => models.filter(m => m.enabled !== false && !m.embeddingsOnly);

export const lastCheck = connectionId => checks.get(connectionId) ?? null;
export const allChecks = () => Object.fromEntries(checks);

export function onCheck(listener) {
  listeners.add(listener);
  return () => { listeners.delete(listener); };
}

// The status bar's items: each connection with its last check. One with no check yet is neither reachable nor broken.
export const healthItems = (connections, known) => connections.map(connection => {
  const check = known[connection.connectionId];
  return check ? { ...connection, ...check, checked: true } : { ...connection, reachable: false, checked: false };
});
