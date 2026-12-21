import { useEffect, useReducer, useState } from 'react';
import { ThreadHistory } from './thread-model.mjs';

// The desktop owns one subscription per run. Serialize registration and release
// for that run when a tab closes and reopens during an outstanding IPC request.
const subscriptions = new Map();
function enqueue(runId, action) {
  const next = (subscriptions.get(runId) || Promise.resolve()).catch(() => {}).then(action);
  subscriptions.set(runId, next);
  next.finally(() => { if (subscriptions.get(runId) === next) subscriptions.delete(runId); }).catch(() => {});
  return next;
}

// One recorded history per open run feeds every sub-tab, so switching tabs never re-reads the journal.
export function useRunHistory(runId, client) {
  const [history] = useState(() => new ThreadHistory());
  const [revision, redraw] = useReducer(value => value + 1, 0);
  const [error, setError] = useState('');
  const [attempt, retry] = useReducer(value => value + 1, 0);
  useEffect(() => {
    if (!runId) return;
    let active = true, frame = 0, subscription;
    setError('');
    const detach = window.rolecrew.subscribe(batch => {
      if (!active || batch.params.runId !== runId) return;
      history.append(batch.params.events);
      if (!frame) frame = requestAnimationFrame(() => { frame = 0; redraw(); });
    });
    enqueue(runId, async () => {
      if (active) subscription = await client.request('events.subscribe', { runId, afterSeq: history.lastSeq });
    }).catch(reason => { if (active) setError(reason.message || 'Could not open the thread.'); });
    return () => {
      active = false;
      detach();
      cancelAnimationFrame(frame);
      enqueue(runId, async () => { if (subscription) await client.request('events.unsubscribe', subscription); }).catch(() => {});
    };
  }, [runId, client, history, attempt]);
  return { history, revision, error, retry };
}
