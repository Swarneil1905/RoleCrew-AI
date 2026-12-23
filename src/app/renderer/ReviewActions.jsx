import React, { useState } from 'react';
import { Button, Card, Kbd, Switch } from '../design/components.jsx';
import { useDraft } from './ApprovalRow.jsx';
import { approveParams, canApprove, reusable, ruleScope } from './review-model.mjs';

const outcomes = { approve: 'Approved', reject: 'Rejected', edit: 'Instruction revised' };

export function ReviewActions({ row, open, submit, busy, workspace, blocked }) {
  const item = row.request;
  const [{ mode, note }, update] = useDraft(item.runId, row);
  const [save, setSave] = useState(false);
  const jump = <Button data-open-run onClick={open}>Open in run</Button>;
  const question = item.kind === 'ask_human';
  if (!row.pending) return <Card className="review-actions">
    <div><strong>{question && item.decision === 'approve' ? 'Answered' : outcomes[item.decision]}</strong>
      {item.automatic && ' automatically'}{item.note && <p>{item.note}</p>}</div>{jump}
  </Card>;

  const allowed = reusable(row);
  const enable = canApprove(row) && !busy && !blocked;
  const approve = () => {
    if (!enable || (save && !allowed)) return;
    const params = approveParams(row);
    if (save) params.alwaysAllowRuleId = item.savableRuleId;
    submit(params);
  };
  const select = mode => update({ mode, note: '' });
  const asking = mode === 'allow';
  const editing = mode === 'edit';
  const decide = (decision, text) => submit({ approvalId: item.approvalId, decision, note: text });
  if (mode || question) return <Card className="review-actions">
    <form onSubmit={event => {
      event.preventDefault();
      if (busy) return;
      if (asking && allowed) submit({ ...approveParams(row), alwaysAllowRuleId: item.savableRuleId });
      else if (!asking && note.trim()) decide(question ? 'approve' : mode, mode === 'reject' ? note : note.trim());
    }}>
      {asking ? <p>{ruleScope}</p> : <label>{question ? 'Your answer' : editing ? 'Replacement instruction' : 'Rejection note'}
        <textarea autoFocus={!question} required rows={2} value={note} disabled={busy} onChange={event => update({ note: event.target.value })} />
      </label>}
      {question ? <Button disabled={busy} onClick={() => decide('reject', note.trim() || null)}>Decline</Button>
        : <Button disabled={busy} onClick={() => select(null)}>Cancel</Button>}
      {jump}
      <Button type="submit" variant="primary" disabled={busy || (asking ? !allowed : !note.trim())}>
        {question ? 'Send answer' : asking ? 'Confirm crew rule' : editing ? 'Submit instruction' : 'Confirm rejection'}
      </Button>
    </form>
  </Card>;
  return <Card className="review-actions">
    {allowed ? <div><div className="review-rule">
      <Switch label="Allow matching model requests" checked={save} onChange={setSave} disabled={busy} />
      Allow matching model requests</div>{save && <p>{ruleScope}{workspace && ' Workspace: ' + workspace}</p>}</div>
      : <span>{item.kind === 'write' ? 'This approval covers only this edit.' : 'This approval covers only this request.'}</span>}
    <Button variant="ghost" data-reject onClick={() => select('reject')} disabled={busy}>Reject with note</Button>
    {jump}
    <Button data-approve variant="primary" size={36} disabled={!enable || (save && !allowed)} onClick={approve} aria-keyshortcuts="Control+Enter">
      {item.replyIssue && item.previewId === item.approvalId ? 'Retry' : save ? 'Approve and save rule' : 'Approve'} <Kbd hidden>Ctrl ↵</Kbd>
    </Button>
  </Card>;
}
