// Pure logic for the Local models screen: download state from profile events, and display labels.
const modelName = /^[A-Za-z0-9][A-Za-z0-9._:/-]{0,127}$/;
export const validModelName = text => modelName.test(text.trim());

// Folds model.* events from the profile stream into per-model download state. Events older than `since` (an ISO time) are history, not this session.
export function applyPullEvents(state, events, since = '') {
  const pulls = { ...state };
  for (const { type, at, payload } of events) {
    if (!type?.startsWith('model.') || payload?.connectionId !== 'ollama' || (since && at < since)) continue;
    const id = payload.modelId;
    if (type === 'model.pull_progress') pulls[id] = { phase: 'downloading', status: payload.status, completed: payload.completed, total: payload.total };
    else if (type === 'model.pull_completed') pulls[id] = { phase: 'done' };
    else if (type === 'model.pull_failed') pulls[id] = { phase: 'failed', code: payload.code, message: payload.message };
    else if (type === 'model.removed') delete pulls[id];
  }
  return pulls;
}

export const percent = pull => Number.isFinite(pull?.total) && pull.total > 0 && Number.isFinite(pull.completed)
  ? Math.min(100, Math.floor(pull.completed / pull.total * 100)) : null;

export function formatBytes(bytes) {
  if (!Number.isFinite(bytes) || bytes <= 0) return 'Unknown';
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let value = bytes, unit = 0;
  while (value >= 1000 && unit < units.length - 1) { value /= 1000; unit++; }
  return `${unit === 0 || value >= 100 ? Math.round(value) : value.toFixed(1)} ${units[unit]}`;
}

const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
export function formatDate(text) {
  const at = new Date(text ?? NaN);
  return Number.isNaN(at.getTime()) ? 'Unknown' : `${at.getUTCDate()} ${months[at.getUTCMonth()]} ${at.getUTCFullYear()}`;
}

export const isInstalled = (model, installed) => installed.some(item => item.model === model || item.model === model + ':latest');
