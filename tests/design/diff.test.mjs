import test from 'node:test';
import assert from 'node:assert/strict';
import { parsePatch, splitLines } from '../../src/app/renderer/diff-model.mjs';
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
