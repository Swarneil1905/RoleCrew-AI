const assert = require('node:assert/strict');

// Diff tab: file list with states, unified and side-by-side views, keyboard-only review and a 2,000-line patch.
module.exports = async function diffWalkthrough({ js, until, emit, contents, requests }) {
  const at = new Date().toISOString();
  const event = (seq, type, payload) => ({ seq, type, payload, actor: { kind: 'agent', id: 'lead' }, at, runId: 'second-run' });
  const large = '@@ -1,1000 +1,1000 @@\n' + Array.from({ length: 2000 }, (_, i) => (i % 2 ? '+' : '-') + 'value_' + Math.floor(i / 2) + ' = compute(' + i + ');').join('\n');
  await until(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === 'Second independent run'`);
  emit({ runId: 'second-run', events: [
    event(30, 'rolecrew.workspace.lease_granted', { agentId: 'lead', branch: 'rolecrew/second-run/lead' }),
    event(31, 'rolecrew.workspace.diff_updated', { proposalId: 'applied-1', state: 'applied', files: [
      { path: 'tests/HeaderTests.cs', added: 2, removed: 0, patch: '@@ -0,0 +1,2 @@\n+[Fact]\n+public void StripsBom() {}' }] }),
    event(32, 'rolecrew.workspace.diff_updated', { proposalId: 'large-1', state: 'proposed', files: [
      { path: 'src/Generated.cs', added: 1000, removed: 1000, patch: large }] })] });
  await js(`document.querySelector('#Run-diff').click()`);
  await until(`document.querySelector('#Run-diff').textContent === 'Changes2' && !!document.querySelector('.diff-files')`);
  assert.deepEqual(await js(`[...document.querySelectorAll('.diff-file')].map(f => f.querySelector('.diff-file-path').textContent + ' '
    + f.querySelector('.diff-file-state').textContent + ' ' + f.querySelector('.diff-file-counts').textContent)`),
  ['tests/HeaderTests.cs On branch +2 −0', 'src/Generated.cs Proposed +1000 −1000']);
  assert.match(await js(`document.querySelector('.diff-toolbar').textContent`), /Proposed by lead · branch rolecrew\/second-run\/lead/);

  // Keyboard only: the file list takes arrows, Alt+arrows work anywhere in the tab.
  await js(`document.querySelector('.diff-files').focus()`);
  await js(`document.activeElement.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true, cancelable: true }))`);
  await until(`document.querySelector('.diff-file[aria-selected=true] .diff-file-path').textContent === 'src/Generated.cs'`);
  assert.equal(await js(`document.querySelector('.diff-files').getAttribute('aria-activedescendant')`), 'diff-file-1');
  await until(`document.querySelector('.diff-viewport')?.getAttribute('aria-rowcount') === '2001'`);
  const rendered = await js(`document.querySelectorAll('.diff-row').length`);
  assert.ok(rendered > 10 && rendered < 120, 'a 2,000-line patch renders only the visible rows: ' + rendered);
  await js(`document.querySelector('.diff-viewport').focus()`);
  const started = Date.now();
  for (let step = 1; step <= 20; step++) {
    await js(`(() => { const v = document.querySelector('.diff-viewport'); v.scrollTop = ${step} * (v.scrollHeight - v.clientHeight) / 20;
      v.dispatchEvent(new Event('scroll')); })()`);
  }
  await until(`[...document.querySelectorAll('.diff-row')].some(row => row.textContent.includes('value_999 = compute(1999);'))`);
  // A slow CI runner is several times slower than a laptop; 10 seconds still fails an O(n squared) render.
  assert.ok(Date.now() - started < 10000, 'scrolling through the whole patch stays responsive');
  assert.ok(await js(`document.querySelectorAll('.diff-row').length`) < 120);
  await js(`document.activeElement.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', altKey: true, bubbles: true, cancelable: true }))`);
  await until(`document.querySelector('.diff-file[aria-selected=true] .diff-file-path').textContent === 'tests/HeaderTests.cs'`);
  await js(`[...document.querySelectorAll('.diff-modes button')].find(b => b.textContent === 'Side by side').click()`);
  await until(`document.querySelector('.diff-viewport').getAttribute('aria-label') === 'Side-by-side patch for tests/HeaderTests.cs'`);
  assert.match(await js(`document.querySelector('.diff-row:not(.diff-hunk)').textContent`), /Added \+\[Fact\]/);
  await js(`[...document.querySelectorAll('.diff-modes button')].find(b => b.textContent === 'Unified').click()`);

  // Two consecutive Alt+Down jumps from inside the patch viewport keep focus there, and PageDown then scrolls it.
  // Real key events, so the browser's own PageDown scrolling is what is checked.
  emit({ runId: 'second-run', events: [event(33, 'rolecrew.workspace.diff_updated', { proposalId: 'parser-1', state: 'proposed', files: [
    { path: 'src/Parser.cs', added: 300, removed: 0, patch: '@@ -0,0 +1,300 @@\n' + Array.from({ length: 300 }, (_, i) => '+line ' + i).join('\n') }] })] });
  await until(`document.querySelector('#Run-diff').textContent === 'Changes3'`);
  await js(`document.querySelector('.diff-file[data-path="tests/HeaderTests.cs"]').click()`);
  await until(`document.querySelector('.diff-viewport')?.getAttribute('aria-label') === 'Unified patch for tests/HeaderTests.cs'`);
  await js(`document.querySelector('.diff-viewport').focus()`);
  // Native scrolling (PageDown) needs the window to have focus; synthetic input alone does not give it.
  contents.focus();
  const press = (keyCode, modifiers = []) => { for (const type of ['keyDown', 'keyUp']) contents.sendInputEvent({ type, keyCode, modifiers }); };
  for (const path of ['src/Generated.cs', 'src/Parser.cs']) {
    press('Down', ['alt']);
    await until(`document.querySelector('.diff-viewport')?.getAttribute('aria-label') === 'Unified patch for ${path}'`);
    assert.equal(await js(`document.activeElement.classList.contains('diff-viewport')`), true, 'focus stays in the patch viewport after Alt+Down to ' + path);
  }
  assert.equal(await js(`document.querySelector('.diff-viewport').scrollTop`), 0, 'a new file starts at its top');
  press('PageDown');
  await until(`document.querySelector(".diff-viewport").scrollTop >= document.querySelector(".diff-viewport").clientHeight / 2`);
  // UI-50: a pending write that names the open file puts Approve write and Reject with note in the Diff header.
  const write = (seq, id) => [event(seq, 'rolecrew.dispatch.previewed', { previewId: id, agentId: 'lead', provider: 'ollama', model: 'm',
    endpoint: 'http://localhost:11434', packet: 'packet', consentScope: 'scope-' + id, estTokensIn: 1, estTokensOut: 1, estUsd: null }),
  event(seq + 1, 'rolecrew.approval.requested', { approvalId: id, previewId: id, kind: 'write', detail: 'Write src/Parser.cs',
    files: ['src/Parser.cs'], proposalId: 'parser-1', agentId: 'lead' })];
  const actions = `[...document.querySelectorAll('.diff-actions button')].map(b => b.textContent).join()`;
  const decisions = () => requests.filter(request => request.method === 'approvals.decide');
  emit({ runId: 'second-run', events: write(40, 'write-1') });
  await until(`${actions} === 'Approve write,Reject with note'`);
  await js(`document.querySelector('.diff-file[data-path="tests/HeaderTests.cs"]').click()`);
  await until(`!document.querySelector('.diff-actions')`);
  await js(`document.querySelector('.diff-file[data-path="src/Parser.cs"]').click()`);
  await until(`${actions} === 'Approve write,Reject with note'`);
  // The layout choice is remembered.
  await js(`[...document.querySelectorAll('.diff-modes button')].find(b => b.textContent === 'Side by side').click()`);
  assert.equal(await js(`localStorage.getItem('rolecrew.diff.mode')`), 'split');
  await js(`[...document.querySelectorAll('.diff-modes button')].find(b => b.textContent === 'Unified').click()`);
  assert.equal(await js(`localStorage.getItem('rolecrew.diff.mode')`), 'unified');
  // Approve write sends the decision the thread card would send, and the recorded decision removes the buttons.
  await js(`[...document.querySelectorAll('.diff-actions button')].find(b => b.textContent === 'Approve write').click()`);
  await until(`document.querySelector('.diff-toolbar small[role=status]')?.textContent.includes('Waiting for the recorded decision')`);
  assert.deepEqual(decisions().at(-1).params, { approvalId: 'write-1', decision: 'approve', consentScope: 'scope-write-1' });
  emit({ runId: 'second-run', events: [event(42, 'rolecrew.approval.decided', { approvalId: 'write-1', decision: 'approved' })] });
  await until(`!document.querySelector('.diff-actions')`);
  // Reject with note needs a note, then sends it.
  emit({ runId: 'second-run', events: write(43, 'write-2') });
  await until(`${actions} === 'Approve write,Reject with note'`);
  await js(`[...document.querySelectorAll('.diff-actions button')].find(b => b.textContent === 'Reject with note').click()`);
  await until(`document.activeElement?.matches('.diff-reject textarea')`);
  assert.equal(await js(`document.querySelector('.diff-reject button[type=submit]').disabled`), true, 'a rejection needs a note');
  await js(`{ const box = document.querySelector('.diff-reject textarea');
    Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(box, 'Keep the parser as it is.');
    box.dispatchEvent(new Event('input', { bubbles: true })); } true`);
  await js(`document.querySelector('.diff-reject button[type=submit]').click()`);
  await until(`document.querySelector('.diff-toolbar small[role=status]')?.textContent.includes('Waiting for the recorded decision')`);
  assert.deepEqual(decisions().at(-1).params, { approvalId: 'write-2', decision: 'reject', note: 'Keep the parser as it is.' });
  emit({ runId: 'second-run', events: [event(45, 'rolecrew.approval.decided', { approvalId: 'write-2', decision: 'rejected', note: 'Keep the parser as it is.' })] });
  await until(`!document.querySelector('.diff-actions') && !document.querySelector('.diff-reject')`);
  await js(`document.querySelector('#Run-thread').click()`);
  await until(`!!document.querySelector('.thread-viewport')`);
  assert.match(await js(`document.querySelector('.thread-viewport').textContent`), /Keep the parser as it is\./);
};
