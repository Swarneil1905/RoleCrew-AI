import React, { useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { clearDraft, readDraft, saveDraft } from './approval-drafts.mjs';
import './approval.css';

const stateLabels = { approve: 'Approved', reject: 'Rejected', edit: 'Instruction revised' };
// Ctrl+Enter is the one shortcut that acts while typing a note: it submits the note's form (spec section 7).
const submitOnCtrlEnter = event => {
  if (event.key !== 'Enter' || !event.ctrlKey || event.shiftKey || event.altKey) return;
  event.preventDefault();
  event.stopPropagation();
  event.currentTarget.form?.requestSubmit();
};

function Paths({ files }) {
  return files?.length ? <ul>{files.map((path, index) => <li key={index}><code>{path}</code></li>)}</ul>
    : <span>{Array.isArray(files) ? 'None' : 'File list unavailable'}</span>;
}

export function PacketSheet({ row, onClose }) {
  const dialog = useRef(null);
  useEffect(() => {
    const sheet = dialog.current;
    sheet.showModal();
    return () => sheet.close();
  }, []);
  const preview = row.preview;
  return createPortal(<dialog className="packet-sheet" ref={dialog} aria-labelledby="packet-sheet-title"
    onCancel={event => { event.preventDefault(); onClose(); }}>
    <header><h2 id="packet-sheet-title">Dispatch packet</h2><button type="button" onClick={onClose} autoFocus>Close</button></header>
    <p>{[preview?.agentId, preview?.provider, preview?.model].filter(Boolean).join(' · ')}</p>
    {preview?.endpoint && <p className="muted">{preview.endpoint}</p>}
    <h3>Exact text</h3>
    {typeof preview?.packet === 'string' ? <pre>{preview.packet}</pre> : <p>The exact text was not recorded.</p>}
    <h3>Files sent</h3>
    <p>{typeof preview?.packet === 'string' ? 'None. This dispatch contains text only.' : 'Dispatch file information unavailable.'}</p>
    {row.request?.turnId && <><h3>Operation requested</h3><pre>{row.text}</pre><h3>Affected files</h3><Paths files={row.request.files} /></>}
  </dialog>, document.body);
}

// A draft survives remounts for the same run and approval; it is dropped once the decision is recorded.
function useDraft(runId, row) {
  const [draft, setDraft] = useState(() => readDraft(runId, row.approvalId));
  useEffect(() => { if (!row.pending) clearDraft(runId, row.approvalId); }, [runId, row.approvalId, row.pending]);
  const update = change => setDraft(current => {
    const next = { ...current, ...change };
    saveDraft(runId, row.approvalId, next);
    return next;
  });
  return [draft, update];
}

export function ApprovalRow({ row, runId, showPacket, showChanges, decide, submission }) {
  const [{ mode, note }, updateDraft] = useDraft(runId, row);
  const chosen = useRef(false); // Focus the note only when the owner picks an action, not when a saved draft remounts.
  const setNote = value => updateDraft({ note: value });
  const { request, preview } = row;
  const dispatch = row.approvalId === preview?.previewId;
  const canApprove = typeof preview?.packet === 'string' && (!dispatch || !!preview.consentScope);
  const busy = submission?.busy;
  const needsNote = mode === 'edit' || (mode === 'reject' && !!request);
  const estimate = request && 'estUsd' in request ? request.estUsd : preview?.estUsd;
  if (request?.kind === 'ask_human') {
    return <section className="approval-card" aria-label={row.text}>
      <header><strong>{row.text}</strong><span>{row.pending ? 'Needs you' : stateLabels[row.state] || row.state}</span></header>
      {row.pending ? <form className="approval-form" onSubmit={event => {
        event.preventDefault();
        if (!busy && note.trim()) decide(row, { approvalId: row.approvalId, decision: 'approve', note: note.trim() });
      }}>
        <label>Your answer<textarea required value={note} onChange={event => setNote(event.target.value)} disabled={busy}
          onKeyDown={submitOnCtrlEnter} /></label>
        <button type="submit" disabled={busy || !note.trim()}>Send answer</button>
        <button type="button" disabled={busy}
          onClick={() => decide(row, { approvalId: row.approvalId, decision: 'reject', note: note.trim() || null })}>Decline</button>
      </form> : row.note && <p>{row.note}</p>}
      {submission?.error && <p role="alert">{submission.error}</p>}
    </section>;
  }
  function selectMode(next) { chosen.current = true; updateDraft({ mode: next, note: '' }); }
  function submit(decision, alwaysAllowRuleId) {
    if (!row.pending || busy || (decision === 'approve' && !canApprove)) return;
    const params = { approvalId: row.approvalId, decision };
    if (decision === 'approve' && dispatch) {
      if (request) params.consentScope = preview.consentScope;
      else params.note = preview.consentScope; // Earlier hosts bind dispatch consent through note.
    } else if (decision !== 'approve' && needsNote) {
      if (!note.trim()) return;
      params.note = note;
    }
    if (alwaysAllowRuleId) params.alwaysAllowRuleId = alwaysAllowRuleId;
    decide(row, params);
  }
  return <section className={'approval-card' + (row.pending ? ' awaiting' : '')} aria-label={row.text}>
    <header><strong>{row.text}</strong><span>{stateLabels[row.state] || row.state}</span></header>
    {row.pending && <div className="approval-meta">
      {preview?.endpoint && <span>{preview.endpoint}</span>}
      <span>{estimate == null ? 'Price unknown' : '$' + estimate + ' est.'}</span>
      {preview?.estTokensIn != null && <span>{preview.estTokensIn} input · {preview.estTokensOut} output tokens</span>}
    </div>}
    {!!request?.files?.length && <div>Affected files <Paths files={request.files} /></div>}
    {row.pending && row.rule && <div className="approval-rule">Asked because: {row.rule}</div>}
    {row.note && <p>{row.note}</p>}
    <div className="approval-actions">
      {row.pending && <button type="button" className="approval-primary" data-approve disabled={busy || !canApprove || mode !== null}
        aria-keyshortcuts="Control+Enter" onClick={() => submit('approve')}>Approve <kbd>Ctrl+Enter</kbd></button>}
      <button type="button" data-packet
        onClick={event => showPacket(row, event.currentTarget)}>{row.pending ? 'Show what will be sent' : 'View packet'}</button>
      {showChanges && !!request?.files?.length && <button type="button" data-changes
        onClick={() => showChanges({ path: request.files[0], proposalId: request.proposalId ?? null, beforeSeq: row.requestSeq })}>Show changes</button>}
      {row.pending && <>
        {request && (!dispatch || request.savableRuleId) && <button type="button" disabled={busy} onClick={() => selectMode('edit')}>Edit instruction</button>}
        <button type="button" data-reject disabled={busy} aria-keyshortcuts="Control+Shift+Backspace"
          onClick={() => selectMode('reject')}>{request ? 'Reject with note' : 'Reject'}</button>
        {request?.savableRuleId && <button type="button" disabled={busy || !canApprove} onClick={() => selectMode('allow')}>Always allow for this crew</button>}
      </>}
    </div>
    {row.pending && mode && <form className="approval-form" onSubmit={event => {
      event.preventDefault();
      if (mode === 'allow') submit('approve', request.savableRuleId); else submit(mode);
    }}>
      {mode === 'allow' ? <p>Allow {row.actor} to repeat “{row.text}” for this crew under rule <code>{request.savableRuleId}</code>?</p>
        : needsNote ? <label>{mode === 'edit' ? 'Replacement instruction' : 'Rejection note'}<textarea autoFocus={chosen.current} required rows={2}
          onKeyDown={submitOnCtrlEnter}
          value={note} disabled={busy} onChange={event => setNote(event.target.value)} /></label>
        : <p>Reject this dispatch?</p>}
      <button type="submit" disabled={busy || (needsNote && !note.trim())}>
        {mode === 'edit' ? 'Submit instruction' : mode === 'reject' ? 'Confirm rejection' : 'Confirm crew rule'}</button>
      <button type="button" disabled={busy} onClick={() => selectMode(null)}>Cancel</button>
    </form>}
    {row.pending && busy && <small role="status">Waiting for the recorded decision…</small>}
    {row.pending && submission?.error && <p role="alert">{submission.error}</p>}
  </section>;
}

