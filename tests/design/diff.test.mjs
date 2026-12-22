import test from 'node:test';
import assert from 'node:assert/strict';
import { diffFiles, longestLine, parsePatch, readMode, resolveRevision, splitLines, writeApproval } from '../../src/app/renderer/diff-model.mjs';
import { ThreadHistory } from '../../src/app/renderer/thread-model.mjs';

test('diff hunks keep real line numbers, blank lines and literal patch markers', () => {
  const rows = parsePatch('--- a/report\n+++ b/report\n@@ -40,3 +80,2 @@\n same\n---old\n-\n+++new\n\\ No newline at end of file\n@@ -99,0 +144 @@\n+tail\n');
  assert.deepEqual(rows.filter(x => x.kind === 'add').map(x => [x.right,x.text]), [[81,'++new'],[144,'tail']]);
  assert.deepEqual(rows.filter(x => x.kind === 'del').map(x => [x.left,x.text]), [[41,'--old'],[42,'']]);
  const split = splitLines(rows);
  assert.ok(split.some(pair => pair.before?.left === 41 && pair.after?.right === 81));
  assert.ok(split.some(pair => pair.before?.left === 42 && !pair.after));
  assert.equal(parsePatch('@@\n-old\n+new')[2].right, null);
});

test('thread retains each proposal, updates its files and accepts older summaries', () => {
  const h = new ThreadHistory();
  function record(seq, payload) { h.append([{ seq, type:'rolecrew.workspace.diff_updated', at:'2026-11-27T00:00:00Z', actor:{kind:'agent',id:'Engineer'},payload }]); }
  const a = {path:'a',added:1,removed:0,patch:'@@ -0,0 +1 @@\n+ok'};
  record(1,{proposalId:'t/1',state:'proposed',files:[a],added:1,removed:0});
  record(2,{proposalId:'t/1',state:'applied',files:[a],added:1,removed:0});
  record(3,{files:[{path:'old',added:3,removed:2}],added:3,removed:2});
  assert.equal(h.diffs.size,2);
  assert.equal(h.diffs.get('t/1').files.get('a').patch,a.patch);
  assert.equal(h.diffs.get('t/1').state,'applied');
  assert.equal(h.diffs.get('t/1').actor,'Engineer');
  record(4,{proposalId:'t/1',state:'rejected',files:[{...a,path:'b'}],added:1,removed:0});
  assert.deepEqual(diffFiles(h.diffs).slice(0, 2).map(f => [f.path, f.state]), [['a', 'applied'], ['b', 'rejected']]);
});

test('the Diff tab lists each changed file once with the state of its latest change set', () => {
  const file = (path, added, removed) => [path, { path, added, removed, patch: '@@ -1 +1 @@\n-a\n+b' }];
  const proposals = new Map([
    ['p1', { id: 'p1', actor: 'Lead', branch: 'rolecrew/lead', state: 'applied', files: new Map([file('src/A.cs', 3, 1), file('src/B.cs', 1, 0)]) }],
    ['p2', { id: 'p2', actor: 'Reviewer', branch: undefined, state: 'proposed', files: new Map([file('src/B.cs', 2, 2), file('docs/C.md', 5, 0)]) }]
  ]);
  const files = diffFiles(proposals);
  assert.deepEqual(files.map(f => [f.path, f.state, f.actor, f.added, f.removed]),
    [['src/A.cs', 'applied', 'Lead', 3, 1], ['src/B.cs', 'proposed', 'Reviewer', 2, 2], ['docs/C.md', 'proposed', 'Reviewer', 5, 0]]);
  assert.equal(files[0].branch, 'rolecrew/lead');
  assert.deepEqual(diffFiles(new Map()), []);
});

test('unified and side-by-side rows keep a stable shape for virtual scrolling', () => {
  const patch = '@@ -1,2001 +1,2001 @@\n' + Array.from({ length: 2000 }, (_, i) => (i % 2 ? '+' : '-') + 'line ' + i).join('\n');
  const rows = parsePatch(patch);
  assert.equal(rows.length, 2001);
  const pairs = splitLines(rows);
  assert.equal(pairs.length, 1001);
  assert.ok(pairs.slice(1).every(pair => pair.before?.kind === 'del' && pair.after?.kind === 'add'));
  assert.equal(longestLine(rows), '@@ -1,2001 +1,2001 @@'.length, 'hunk headers count too');
});

test('every revision of a file stays reachable and a link resolves only the proposal it names', () => {
  const history = new ThreadHistory();
  const record = (seq, payload) => history.append([{ seq, type: 'rolecrew.workspace.diff_updated', at: '2026-11-27T00:00:00Z',
    actor: { kind: 'agent', id: 'lead' }, payload: { added: 1, removed: 1, ...payload } }]);
  const file = (path, text) => ({ path, added: 1, removed: 1, patch: '@@ -1 +1 @@\n-a\n+' + text });
  record(1, { proposalId: 't1/p1', state: 'proposed', files: [file('src/A.cs', 'first')] });
  record(2, { proposalId: 't1/p1', state: 'applied', files: [file('src/A.cs', 'first')] });
  record(3, { proposalId: 't2/p2', state: 'proposed', files: [file('src/A.cs', 'second')] });
  record(4, { files: [{ path: 'src/Old.cs', added: 2, removed: 0 }] });
  const files = diffFiles(history.diffs);
  assert.deepEqual(files.map(f => [f.path, f.proposalId, f.state]), [['src/A.cs', 't2/p2', 'proposed'], ['src/Old.cs', 'event:4', 'recorded']]);
  assert.deepEqual(files[0].revisions.map(r => [r.proposalId, r.state, r.patch.slice(-6)]), [['t1/p1', 'applied', '+first'], ['t2/p2', 'proposed', 'second']]);
  assert.equal(resolveRevision(files, 'src/A.cs', 't1/p1').revision.patch.endsWith('+first'), true, 'the earlier approval opens its own patch');
  assert.equal(resolveRevision(files, 'src/A.cs', 't2/p2').revision.patch.endsWith('+second'), true);
  assert.equal(resolveRevision(files, 'src/A.cs').revision.proposalId, 't2/p2', 'without a citation the latest revision shows');
  assert.deepEqual(resolveRevision(files, 'src/B.cs', 't1/p1'), { missing: 'revision' }, 'a request for B with only A recorded');
  assert.deepEqual(resolveRevision(files, 'src/A.cs', 't9/p9'), { missing: 'revision' }, 'a proposal missing from history');
  assert.deepEqual(resolveRevision(files, 'src/A.cs', null), { missing: 'citation' }, 'an older approval never guesses');
});

test('an approval link shows its proposal as recorded before the request, even after the runtime updates it', () => {
  const at = '2026-11-27T00:00:00Z', actor = { kind: 'agent', id: 'lead' };
  const diff = (seq, state, text) => ({ seq, at, actor, type: 'rolecrew.workspace.diff_updated',
    payload: { proposalId: 't1/item', state, added: 1, removed: 0, files: [{ path: 'a.cs', added: 1, removed: 0, patch: '@@ -0,0 +1 @@\n+' + text }] } });
  const ask = (seq, approvalId, proposalId) => ({ seq, at, actor, type: 'rolecrew.approval.requested',
    payload: { approvalId, turnId: 't1', proposalId, kind: 'write', detail: approvalId, files: ['a.cs'], rule: 'r' } });
  const events = [diff(1, 'proposed', 'before'), ask(2, 'write', 't1/item'), diff(3, 'applied', 'after'), ask(4, 'early', 't1/late'),
    { ...diff(5, 'proposed', 'late'), payload: { ...diff(5, 'proposed', 'late').payload, proposalId: 't1/late' } }];
  // Live (one event at a time) and replay (one batch from the journal) build the same projection.
  for (const batches of [events.map(event => [event]), [events]]) {
    const h = new ThreadHistory();
    for (const batch of batches) h.append(batch);
    const files = diffFiles(h.diffs);
    const write = h.visible('Needs you').find(row => row.approvalId === 'write');
    const pinned = resolveRevision(files, 'a.cs', write.request.proposalId, h.diffs, write.requestSeq);
    assert.equal(pinned.revision.patch.endsWith('+before'), true, 'the approval sees what it was asked about');
    assert.equal(pinned.revision.state, 'proposed');
    assert.equal(pinned.revision.asRecorded, true);
    assert.equal(resolveRevision(files, 'a.cs', 't1/item', h.diffs).revision.patch.endsWith('+after'), true, 'ordinary Diff shows the applied result');
    const early = h.visible('Needs you').find(row => row.approvalId === 'early');
    assert.deepEqual(resolveRevision(files, 'a.cs', 't1/late', h.diffs, early.requestSeq), { missing: 'revision' },
      'a patch recorded only after the request is not evidence for it');
  }
});

test('a counts-only or null patch recorded for an approval never inherits a later update of the same proposal', () => {
  const at = '2026-11-27T00:00:00Z', actor = { kind: 'agent', id: 'lead' };
  for (const earlier of [{ path: 'b', added: 1, removed: 0 }, { path: 'b', added: 1, removed: 0, patch: null }]) {
    const history = new ThreadHistory();
    history.append([
      { seq: 1, at, actor, type: 'rolecrew.workspace.diff_updated', payload: { proposalId: 't/item', state: 'proposed', added: 1, removed: 0, files: [earlier] } },
      { seq: 2, at, actor, type: 'rolecrew.approval.requested',
        payload: { approvalId: 'w', turnId: 't', proposalId: 't/item', kind: 'write', detail: 'w', files: ['b'], rule: 'r' } },
      { seq: 3, at, actor, type: 'rolecrew.workspace.diff_updated', payload: { proposalId: 't/item', state: 'applied', added: 1, removed: 0,
        files: [{ path: 'b', added: 1, removed: 0, patch: 'ONLY AFTER' }] } }]);
    const files = diffFiles(history.diffs);
    const row = history.visible('Needs you')[0];
    const pinned = resolveRevision(files, 'b', 't/item', history.diffs, row.requestSeq).revision;
    assert.equal(pinned.patch, null, 'the approval shows only the counts it was asked about: ' + JSON.stringify(earlier));
    assert.deepEqual([pinned.state, pinned.added, pinned.asRecorded], ['proposed', 1, true]);
    assert.equal(resolveRevision(files, 'b', 't/item', history.diffs).revision.patch, 'ONLY AFTER', 'ordinary Diff shows the applied text');
  }
});

test('a file shows Approve write and Reject only for the pending write that names it (UI-50)', () => {
  const rows = [
    { approvalId: 'a', pending: false, request: { kind: 'write', files: ['src/A.cs'] } },
    { approvalId: 'b', pending: true, request: { kind: 'write', files: ['src/A.cs', 'src/B.cs'], proposalId: 'p1' } },
    { approvalId: 'c', pending: true, request: { kind: 'write', files: ['src/C.cs'] } },
    { approvalId: 'e', pending: true, request: { kind: 'ask_human', files: ['src/E.cs'] } },
    { approvalId: 'd', pending: true, preview: {} },
  ];
  assert.equal(writeApproval(rows, { path: 'src/B.cs', proposalId: 'p1' }).approvalId, 'b');
  assert.equal(writeApproval(rows, { path: 'src/A.cs', proposalId: 'p1' }).approvalId, 'b');
  assert.equal(writeApproval(rows, { path: 'src/A.cs', proposalId: 'p0' }), undefined, 'another proposal for the same file');
  assert.equal(writeApproval(rows, { path: 'src/C.cs', proposalId: 'p9' }).approvalId, 'c', 'an approval that cites no proposal matches by path');
  assert.equal(writeApproval(rows, { path: 'src/Z.cs', proposalId: 'p1' }), undefined);
  assert.equal(writeApproval(rows, { path: 'src/E.cs', proposalId: 'p1' }), undefined, 'only a write approval gets Approve write');
  assert.equal(writeApproval(rows, { path: 'src/A.cs', proposalId: 'p1', asRecorded: true }), undefined, 'not on an earlier version of the file');
  assert.equal(writeApproval(rows, null), undefined);
});

test('the chosen diff layout is read back, and anything unknown means unified (UI-50)', () => {
  assert.equal(readMode('split'), 'split');
  assert.equal(readMode('unified'), 'unified');
  assert.equal(readMode(null), 'unified');
  assert.equal(readMode('sideways'), 'unified');
});

