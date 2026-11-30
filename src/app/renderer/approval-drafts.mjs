// Unsent approval choices, kept per run and approval while the window is open, so switching sub-tabs, runs or
// scrolling a virtualized row away never loses a typed note. Memory only: drafts are never written to the profile.
const drafts = new Map();
const empty = Object.freeze({ mode: null, note: '' });
const key = (runId, approvalId) => JSON.stringify([runId ?? null, approvalId]);

export function readDraft(runId, approvalId) {
  return drafts.get(key(runId, approvalId)) ?? empty;
}

export function saveDraft(runId, approvalId, draft) {
  if (!draft.mode && !draft.note) drafts.delete(key(runId, approvalId));
  else drafts.set(key(runId, approvalId), { mode: draft.mode ?? null, note: draft.note ?? '' });
}

export function clearDraft(runId, approvalId) {
  drafts.delete(key(runId, approvalId));
}
