import React, { useRef, useState } from 'react';
import { approveParams, canApprove } from './review-model.mjs';

// Approve write and Reject with note for the approval that asks about the open file. They send the same decision as the thread card;
// the thread and this tab update when the decision is recorded. Once sent, the buttons stay off until the record lands and removes them.
export function DiffActions({ row, decide }) {
  const [note, setNote] = useState(null); // null: closed; a string: the rejection note being typed
  const [state, setState] = useState({});
  const reject = useRef(null);
  async function send(params) {
    setState({ busy: true });
    try { await decide(params); setState({ sent: true }); }
    catch (error) { setState({ error: error?.message || 'The decision could not be sent.' }); }
  }
  const off = state.busy || state.sent;
  function close() { setNote(null); requestAnimationFrame(() => reject.current?.focus()); }
  return <>
    <div role="group" aria-label="Decision on this write" className="diff-actions">
      <button type="button" className="primary" disabled={off || !canApprove(row)} onClick={() => send(approveParams(row))}>Approve write</button>
      <button type="button" ref={reject} disabled={off} aria-expanded={note !== null} onClick={() => setNote(note ?? '')}>Reject with note</button>
    </div>
    {note !== null && !state.sent && <form className="diff-reject" onSubmit={event => {
      event.preventDefault();
      if (note.trim() && !off) send({ approvalId: row.approvalId, decision: 'reject', note });
    }}>
      <label>Rejection note<textarea autoFocus required rows={2} value={note} disabled={off} onChange={event => setNote(event.target.value)} /></label>
      <button type="submit" disabled={off || !note.trim()}>Confirm rejection</button>
      <button type="button" disabled={off} onClick={close}>Cancel</button>
    </form>}
    <small role="status">{off ? 'Waiting for the recorded decision…' : ''}</small>
    {state.error && <p role="alert">{state.error}</p>}
  </>;
}
