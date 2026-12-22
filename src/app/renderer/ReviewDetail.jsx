import React, { useEffect, useState } from 'react';
import { AgentTile, Button, Card } from '../design/components.jsx';
import { Patch } from '../design/Patch.jsx';
import { memberRole } from './conversation-model.mjs';
import { diffFiles, parsePatch, resolveRevision, splitLines } from './diff-model.mjs';
import { crewDisplay, isSingleAgent } from './names.mjs';
import { crewName } from './newrun/new-run-model.mjs';
import { useRunHistory } from './use-run-history.js';
import { inboxRow, reviewAge, reviewLabel } from './review-model.mjs';
import { ReviewActions } from './ReviewActions.jsx';

function Changes({ history, item, openRun, unavailable }) {
  const files = diffFiles(history.diffs);
  const proposal = item.proposalId ?? null;
  return <Card className="review-patch">{item.files.map((path, index) => {
    const { revision } = resolveRevision(files, path, proposal, history.diffs, item.seq);
    const rows = parsePatch(revision?.patch || '');
    // The gutter carries the first hunk's line numbers. Keep all additional hunk boundaries and metadata.
    if (/^@@ -\d+(,\d+)? \+\d+(,\d+)? @@$/.test(rows[0]?.text)) rows.shift();
    const open = () => openRun(item.runId, { tab: 'diff', diffPath: path, diffProposal: proposal, diffSeq: item.seq });
    return <Patch key={index} unavailable={unavailable} path={path} added={revision?.added} removed={revision?.removed}
      collapsed={index > 0} rows={rows} pairs={splitLines(rows)} onOpen={open} />;
  })}</Card>;
}

function crewLine(run) {
  if (!run?.crewId) return '';
  if (isSingleAgent(run)) return 'Single agent';
  const name = crewName(crewDisplay(run));
  return /crew$/i.test(name) ? name : name + ' crew';
}

export function ReviewDetail({ client, item, run, goal, now, openRun, submit, busy }) {
  const [preview, setPreview] = useState(null);
  const [error, setError] = useState(false);
  const [attempt, setAttempt] = useState(0);
  const pending = !item.decision && item.kind !== 'ask_human';
  useEffect(() => {
    if (!pending || !item.previewId) return;
    let live = true;
    setError(false);
    client.request('preview.get', { previewId: item.previewId }).then(value => {
      if (!live) return;
      if (value?.previewId === item.previewId && typeof value.packet === 'string') setPreview(value);
      else setError(true);
    }, () => { if (live) setError(true); });
    return () => { live = false; };
  }, [client, item.previewId, pending, attempt]);
  const cited = !!(item.files?.length && item.proposalId);
  const label = reviewLabel(item);
  const { history, error: failure, retry } = useRunHistory(cited ? item.runId : null, client);
  const loading = cited && history.lastSeq < item.seq;
  const row = inboxRow(item, preview);
  const open = () => openRun(item.runId, { tab: 'thread' });
  return <div className="review-detail">
    <div className="review-who"><AgentTile role={memberRole(null, item.agentId)} size={36} />
      <div><h2>{label.heading}</h2>
        {[goal, crewLine(run), reviewAge(item, now)[1]].filter(Boolean).join(' · ')}</div>
    </div>
    <Card className="review-summary">{label.summary}
      {item.replyIssue && <p>{item.replyIssue}</p>}
      {label.original && <details><summary>Original request</summary><pre>{label.original}</pre></details>}
      {pending && item.kind !== 'write' && preview && <>
        <p>{[preview.provider, preview.model, preview.endpoint, item.estUsd == null ? 'Price unknown' : '$' + item.estUsd + ' est.']
          .filter(Boolean).join(' · ')}</p>
        <details open={item.approvalId === item.previewId}><summary>Exact instruction</summary><pre>{preview.packet}</pre></details>
      </>}
    </Card>
    {!!item.files?.length && <Changes history={history} item={item} openRun={openRun} unavailable={failure || loading} />}
    {failure ? <div role="alert">Couldn’t load changes. <Button onClick={retry}>Retry</Button></div>
      : loading && <p role="status">Loading changes…</p>}
    {pending && !item.previewId && <p role="alert">The instruction is unavailable. Open the run to check the request.</p>}
    {pending && item.previewId && !preview && (error
      ? <p role="alert">Couldn’t load the instruction. <Button onClick={() => setAttempt(attempt + 1)}>Retry</Button></p>
      : <p role="status">Loading instruction…</p>)}
    <ReviewActions row={row} open={open} submit={submit} busy={busy} workspace={run?.workspace} blocked={failure || loading} />
  </div>;
}
