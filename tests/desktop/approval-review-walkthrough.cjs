const assert = require('node:assert/strict');

// Approval review round trip: an unsent rejection note survives Show changes and a run switch, each approval opens
// the revision it cites (live and after the journal replays), and an approval that cites nothing reports that.
module.exports = async function approvalReviewWalkthrough({ js, until, key, runs, journals, requests, emit, shot }) {
  const at = '2026-11-27T15:00:00Z';
  const event = (seq, type, payload, actor = { kind: 'agent', id: 'lead' }) => ({ seq, type, payload, actor, at, runId: 'review-run' });
  const patch = text => '@@ -1 +1 @@\n-total = units;\n+' + text;
  const ask = (seq, approvalId, detail, extra) => event(seq, 'rolecrew.approval.requested',
    { approvalId, kind: 'write', agentId: 'lead', detail, files: ['src/Report.cs'], rule: 'The runtime requires permission for this operation.', ...extra });
  // Production shape: RunService namespaces proposal ids by turn and the approval cites the same id.
  journals['review-run'] = [
    event(1, 'rolecrew.workspace.lease_granted', { agentId: 'lead', branch: 'rolecrew/review-run/lead' }),
    event(2, 'rolecrew.workspace.diff_updated', { proposalId: 't1/p1', state: 'proposed', added: 1, removed: 1,
      files: [{ path: 'src/Report.cs', added: 1, removed: 1, patch: patch('total = units - first_revision;') }] }),
    ask(3, 'ask-first', 'Write the first revision', { turnId: 't1', proposalId: 't1/p1' }),
    event(4, 'rolecrew.workspace.diff_updated', { proposalId: 't2/p2', state: 'proposed', added: 1, removed: 1,
      files: [{ path: 'src/Report.cs', added: 1, removed: 1, patch: patch('total = units - second_revision;') }] }),
    ask(5, 'ask-second', 'Write the second revision', { turnId: 't2', proposalId: 't2/p2' }),
    ask(6, 'ask-other', 'Write src/Other.cs', { turnId: 't3', proposalId: 't3/p3', files: ['src/Other.cs'] }),
    ask(7, 'ask-older', 'An older write request', { turnId: 't4' })
  ];
  runs.push({ runId: 'review-run', crewId: 'ollama:test-model', goal: 'Review two patches', state: 'awaiting_approval', lastSeq: 10 });
  const decisions = () => requests.filter(request => request.method === 'approvals.decide').length;
  const before = decisions();
  const card = detail => `document.querySelector('.approval-card[aria-label=${JSON.stringify(detail)}]')`;
  const selected = "document.querySelector('.run-subtabs [role=tab][aria-selected=true]')?.textContent";
  const thread = async () => {
    await js(`document.querySelector('#Run-thread').click()`);
    await until(`${selected} === 'Thread' && !!${card('Write the second revision')}`);
  };
  const changes = async detail => {
    await until(`!!${card(detail)}?.querySelector('[data-changes]')`);
    await js(`${card(detail)}.querySelector('[data-changes]').click()`);
    await until(`${selected}?.startsWith('Diff') && document.querySelector('.diff-toolbar')`);
  };
  const shown = `document.querySelector('.diff-main')?.textContent`;

  await js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
  await until(`!!document.querySelector('[data-run-id="review-run"]')`);
  await js(`document.querySelector('[data-run-id="review-run"]').click()`);
  await until(`document.querySelector('.run-heading h1')?.textContent === 'Review two patches'`);
  await thread();

  // Type a rejection note, then leave and come back through Show changes.
  await js(`[...${card('Write the second revision')}.querySelectorAll('button')].find(b => b.textContent === 'Reject with note').click()`);
  await until(`!!${card('Write the second revision')}.querySelector('textarea')`);
  const note = 'Keep the earlier rounding.\nThen rerun the report.';
  await js(`{ const el = ${card('Write the second revision')}.querySelector('textarea');
    Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(el, ${JSON.stringify(note)});
    el.dispatchEvent(new Event('input', { bubbles: true })); }`);
  await changes('Write the second revision');
  await until(`${shown}.includes('second_revision') && !${shown}.includes('first_revision')`);
  assert.equal(await js(`document.querySelector('.diff-revisions [aria-pressed=true]').textContent`), 'Revision 2 · Proposed');
  await thread();
  assert.equal(await js(`${card('Write the second revision')}.querySelector('textarea').value`), note, 'the exact unsent note survives');
  assert.ok(await js(`[...${card('Write the second revision')}.querySelectorAll('button')].some(b => b.textContent === 'Confirm rejection')`));
  assert.equal(await js(`!!${card('Write the first revision')}.querySelector('.approval-form')`), false, 'drafts do not leak between approvals');

  // The earlier approval opens its own revision of the same file, not the latest one.
  await changes('Write the first revision');
  await until(`${shown}.includes('first_revision') && !${shown}.includes('second_revision')`);
  assert.equal(await js(`document.querySelector('.diff-revisions [aria-pressed=true]').textContent`), 'Revision 1 · Proposed');
  await shot('approval-earlier-revision.png');
  // The runtime then updates that proposal in place (one Codex fileChange item, proposed then applied), and a request
  // cites a patch recorded only after it. Both arrive live; the replay below sees them from the journal.
  const later = [
    event(8, 'rolecrew.workspace.diff_updated', { proposalId: 't1/p1', state: 'applied', added: 1, removed: 1,
      files: [{ path: 'src/Report.cs', added: 1, removed: 1, patch: patch('total = units - first_applied;') }] }),
    ask(9, 'ask-late', 'Write src/Late.cs', { turnId: 't5', proposalId: 't5/p5', files: ['src/Late.cs'] }),
    event(10, 'rolecrew.workspace.diff_updated', { proposalId: 't5/p5', state: 'proposed', added: 1, removed: 0,
      files: [{ path: 'src/Late.cs', added: 1, removed: 0, patch: '@@ -0,0 +1 @@\n+late' }] })];
  journals['review-run'].push(...later);
  emit({ runId: 'review-run', events: later });
  await thread();
  await until(`!!${card('Write src/Late.cs')}`);
  const asRecorded = `${shown}.includes('first_revision') && !${shown}.includes('first_applied') && ${shown}.includes('Shown as recorded')`;
  await changes('Write the first revision');
  await until(asRecorded);
  // Ordinary Diff still reaches the applied result of the same proposal.
  await js(`document.querySelector('.diff-file[data-path="src/Report.cs"]').click()`);
  await until(`${shown}.includes('second_revision')`);
  await js(`document.querySelector('.diff-revisions button').click()`);
  await until(`${shown}.includes('first_applied') && !${shown}.includes('Shown as recorded')`);
  assert.equal(await js(`document.querySelector('.diff-revisions [aria-pressed=true]').textContent`), 'Revision 1 · Applied');
  await thread();
  await changes('Write src/Late.cs');
  await until(`${shown}.includes("not in this run's recorded history") && !document.querySelector('.diff-viewport')`);
  await thread();
  await changes('Write src/Other.cs');
  await until(`${shown}.includes("not in this run's recorded history") && !document.querySelector('.diff-viewport')`);
  await shot('approval-patch-unavailable.png');
  await thread();
  await changes('An older write request');
  await until(`${shown}.includes('did not record which patch') && !document.querySelector('.diff-viewport')`);

  // Another run with an approval of the same id shows no draft; returning replays the journal and keeps the draft.
  await js(`document.querySelector('[data-run-id="second-run"]').click()`);
  await until(`document.querySelector('.run-heading h1')?.textContent === 'Second independent run'`);
  await js(`document.querySelector('#Run-thread').click()`);
  emit({ runId: 'second-run', events: [{ ...ask(90, 'ask-second', 'Same id in another run', { turnId: 'x' }), runId: 'second-run' }] });
  await until(`!!${card('Same id in another run')}`);
  assert.equal(await js(`!!${card('Same id in another run')}.querySelector('.approval-form')`), false, 'drafts do not leak between runs');
  const subscriptions = requests.filter(request => request.method === 'events.subscribe' && request.params.runId === 'review-run').length;
  await js(`document.querySelector('[data-run-id="review-run"]').click()`);
  await until(`document.querySelector('.run-heading h1')?.textContent === 'Review two patches'`);
  assert.ok(requests.filter(request => request.method === 'events.subscribe' && request.params.runId === 'review-run').length > subscriptions,
    'the run was reopened from its journal');
  await thread();
  assert.equal(await js(`${card('Write the second revision')}.querySelector('textarea').value`), note);
  await changes('Write the first revision');
  await until(`${asRecorded} && !${shown}.includes('second_revision')`);
  await thread();
  await changes('Write src/Late.cs');
  await until(`${shown}.includes("not in this run's recorded history")`);
  await thread();
  assert.equal(decisions(), before, 'navigation never submits a decision');

  // Leave the shared walkthrough as it was: the review run closes and leaves the run list.
  await js(`document.querySelector('.editor-tabs [aria-selected=true]').focus()`);
  await key('w', true);
  runs.splice(runs.findIndex(run => run.runId === 'review-run'), 1);
  await js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
  await until(`!document.querySelector('[data-run-id="review-run"]')`);
  await js(`document.querySelector('[data-run-id="second-run"]').click()`);
  await until(`document.querySelector('.run-heading h1')?.textContent === 'Second independent run'`);
};
