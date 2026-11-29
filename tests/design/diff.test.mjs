import test from 'node:test';
import assert from 'node:assert/strict';
import { diffFiles, longestLine, parsePatch, splitLines } from '../../src/app/renderer/diff-model.mjs';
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
