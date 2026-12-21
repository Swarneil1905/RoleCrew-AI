import React from 'react';
import { Button } from '../../design/components.jsx';
import { diffFiles, resolveRevision } from '../diff-model.mjs';
import { readyForEdit } from './native-model.mjs';
import { reviewLabel } from '../review-model.mjs';

export function SummaryRequest({ item, history, historyError, approve, open, busy, error }) {
  const write = item?.kind === 'write' && item.files?.length > 0;
  const path = write && item.files[0];
  const target = write ? { tab: 'diff', diffPath: path, diffProposal: item.proposalId ?? null, diffSeq: item.seq } : { tab: 'thread' };
  const files = write ? diffFiles(history.diffs) : [];
  const { revision } = write && item.files.length === 1
    ? resolveRevision(files, path, target.diffProposal, history.diffs, item.seq) : {};
  const counts = revision?.added != null && revision?.removed != null ? ' · +' + revision.added + ' −' + revision.removed : '';
  return <div className="native-request" role="status">
    <strong>{item ? reviewLabel(item).heading : 'A decision is waiting for you.'}</strong>
    {write && <div>{item.files.join(', ')}{counts}</div>}
    {error && <div role="alert">{error}</div>}
    <div>
      {write && approve && <Button size={30} variant="primary" disabled={busy || !readyForEdit(item, history.lastSeq, historyError)}
        onClick={approve}>Approve</Button>}
      <Button size={30} onClick={() => open(target)}>{write ? 'Review changes' : 'Open conversation'}</Button>
    </div>
  </div>;
}
