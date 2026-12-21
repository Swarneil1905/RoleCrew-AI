const assert = require('node:assert/strict');

// Every spec section 7 shortcut with real key events (sendInputEvent), the typing exceptions, Stop confirmation, and the
// approval-to-diff journey: Show changes, repeated Alt+Down, back to Thread with focus and the rejection draft intact.
module.exports = async function keyboardWalkthrough({ js, until, runs, journals, requests, contents, shot }) {
  const keyMods = { ctrl: 'control', shift: 'shift', alt: 'alt' };
  const press = (keyCode, ...mods) => {
    const modifiers = mods.map(mod => keyMods[mod]);
    contents.sendInputEvent({ type: 'keyDown', keyCode, modifiers });
    // A real keyboard also sends the typed character; Enter types a line break.
    if ((keyCode.length === 1 || keyCode === 'Enter') && !mods.some(mod => mod !== 'shift'))
      contents.sendInputEvent({ type: 'char', keyCode: keyCode === 'Enter' ? String.fromCharCode(13) : keyCode, modifiers });
    contents.sendInputEvent({ type: 'keyUp', keyCode, modifiers });
  };
  const typeText = text => { for (const ch of text) contents.sendInputEvent({ type: 'char', keyCode: ch }); };
  const at = '2026-11-28T09:00:00Z';
  const event = (seq, type, payload, actor = { kind: 'agent', id: 'lead' }) => ({ seq, at, type, payload, actor });
  const patch = name => '@@ -1 +1 @@\n-old ' + name + '\n+new ' + name;
  journals['keys-run'] = [
    event(1, 'rolecrew.dispatch.previewed', { previewId: 'kp', agentId: 'lead', provider: 'ollama', model: 'm', endpoint: 'http://localhost:11434',
      packet: 'Do the work', consentScope: 'ks', estTokensIn: 1, estTokensOut: 2, estUsd: null }),
    event(2, 'rolecrew.approval.decided', { approvalId: 'kp', decision: 'approve' }, { kind: 'user', id: 'owner' }),
    event(3, 'tool.completed', { turnId: 't1', toolCallId: 'c1', name: 'Search', ok: true, argsDigest: 'a1' }),
    event(4, 'rolecrew.workspace.diff_updated', { proposalId: 't1/p1', state: 'proposed', added: 2, removed: 2, files: [
      { path: 'a.cs', added: 1, removed: 1, patch: patch('a') }, { path: 'b.cs', added: 1, removed: 1, patch: patch('b') },
      { path: 'c.cs', added: 1, removed: 1, patch: patch('c') }] }),
    event(5, 'rolecrew.approval.requested', { approvalId: 'keys-a', kind: 'write', agentId: 'lead', turnId: 't1', proposalId: 't1/p1',
      previewId: 'kp', detail: 'Write a.cs', files: ['a.cs'], rule: 'The runtime requires permission for this operation.' }),
    event(6, 'rolecrew.approval.requested', { approvalId: 'keys-b', kind: 'command', agentId: 'lead', turnId: 't1', previewId: 'kp',
      detail: 'Run the tests', files: [], rule: 'The runtime requires permission for this operation.' })];
  runs.push({ runId: 'keys-run', crewId: 'ollama:test-model', goal: 'Keyboard map', state: 'awaiting_approval', lastSeq: 6, pendingApprovals: 2 });
  await js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
  await until(`!!document.querySelector('[data-run-id="keys-run"]')`);
  await js(`document.querySelector('[data-run-id="keys-run"]').click()`);
  await until(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === 'Keyboard map' && document.querySelectorAll('.thread-row').length >= 3`);
  const focusedRow = `document.activeElement?.closest?.('.thread-row')?.querySelector('.approval-card')?.getAttribute('aria-label') || ''`;
  const decisions = () => requests.filter(request => request.method === 'approvals.decide' && request.params.approvalId.startsWith('keys-'));

  // J and K move through rows, Enter expands a tool row, F focuses the filter. The conversation shows the tool line and the
  // two waiting approvals; the settled dispatch is crew activity (RD-05 part 3).
  await js(`document.querySelector('.thread-row').focus()`);
  const first = await js(`document.activeElement.dataset.index`);
  press('J');
  await until(`document.activeElement.dataset.index === String(${first} + 1)`);
  press('K');
  await until(`document.activeElement.dataset.index === '${first}'`);
  await js(`[...document.querySelectorAll('.thread-row')].find(row => /tool call|Ran 1 search/.test(row.textContent)).focus()`);
  press('Enter');
  await until(`document.activeElement.querySelector('button[aria-expanded]')?.getAttribute('aria-expanded') === 'true'`);
  press('F');
  await until(`document.activeElement.closest('.thread-filters') !== null`);

  // Ctrl+Shift+W visits each item waiting for you in turn.
  await js(`document.querySelector('.thread-row').focus()`);
  press('W', 'ctrl', 'shift');
  await until(`${focusedRow}.includes('Write a.cs')`);
  press('W', 'ctrl', 'shift');
  await until(`${focusedRow}.includes('Run the tests')`);
  press('W', 'ctrl', 'shift');
  await until(`${focusedRow}.includes('Write a.cs')`);

  // Ctrl+Shift+Backspace opens the rejection note; while typing, shortcuts type text instead of firing.
  press('Backspace', 'ctrl', 'shift');
  await until(`document.activeElement?.tagName === 'TEXTAREA'`);
  const sidebar = `!!document.querySelector('.sidebar')`;
  const sidebarBefore = await js(sidebar);
  typeText('Hold jk');
  press('B', 'ctrl');
  press('N', 'ctrl');
  await new Promise(resolve => setTimeout(resolve, 200));
  assert.equal(await js(`document.activeElement.value`), 'Hold jk', 'J and K type into the note');
  assert.equal(await js(sidebar), sidebarBefore, 'Ctrl+B does not fire while typing');
  assert.equal(await js(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent`), 'Keyboard map', 'Ctrl+N does not fire while typing');
  press('Enter', 'shift');
  typeText('Retry later');
  await until(`document.activeElement.value?.endsWith('Retry later')`);
  assert.equal(await js(`document.activeElement.value`), 'Hold jk\nRetry later', 'Shift+Enter adds a line');

  // Approval to diff by keyboard: Show changes, Alt+Down twice in the patch, back with Ctrl+Shift+Tab; the draft survives.
  await js(`[...document.activeElement.closest('.approval-card').querySelectorAll('button')].find(b => b.textContent === 'Show changes').focus()`);
  press('Enter');
  await until(`document.querySelector('.diff-viewport')?.getAttribute('aria-label') === 'Unified patch for a.cs'`);
  await js(`document.querySelector('.diff-viewport').focus()`);
  for (const name of ['b.cs', 'c.cs']) {
    press('Down', 'alt');
    await until(`document.querySelector('.diff-viewport')?.getAttribute('aria-label') === 'Unified patch for ${name}'
      && document.activeElement === document.querySelector('.diff-viewport')`);
  }
  press('Up', 'alt');
  await until(`document.querySelector('.diff-viewport')?.getAttribute('aria-label') === 'Unified patch for b.cs'`);
  press('Tab', 'ctrl', 'shift');
  await until(`document.querySelector('.run-frame-head [role=tab][aria-selected=true]')?.textContent === 'Crew'`);
  const note = `document.querySelector('.approval-card[aria-label="Write a.cs"] textarea')`;
  await until(`${note}?.value === 'Hold jk\\nRetry later'`);
  // Ctrl+Enter in the note submits the rejection, the one exception that acts while typing.
  await js(`${note}.focus()`);
  press('Enter', 'ctrl');
  await until(`document.querySelectorAll('.approval-card[aria-label="Write a.cs"] textarea').length === 0`);
  assert.deepEqual(decisions().at(-1)?.params, { approvalId: 'keys-a', decision: 'reject', note: 'Hold jk\nRetry later' });

  // Ctrl+Enter on a focused approval row approves it.
  await js(`[...document.querySelectorAll('.thread-row')].find(row => row.textContent.includes('Run the tests')).focus()`);
  press('Enter', 'ctrl');
  await until(`document.querySelector('.approval-card[aria-label="Run the tests"]')?.textContent.includes('Approved')`);
  assert.deepEqual(decisions().at(-1).params, { approvalId: 'keys-b', decision: 'approve' });

  // Ctrl+. pauses and resumes; Ctrl+Shift+. asks before stopping.
  const run = runs.find(item => item.runId === 'keys-run');
  run.state = 'running';
  await js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
  await until(`document.querySelector('.run-frame-title').textContent.includes('Running')`);
  await js(`document.querySelector('.editor-main').focus()`);
  press('.', 'ctrl');
  await until(`document.querySelector('.run-frame-title').textContent.includes('Paused')`);
  press('.', 'ctrl');
  await until(`document.querySelector('.run-frame-title').textContent.includes('Running')`);
  press('.', 'ctrl', 'shift');
  await until(`!!document.querySelector('.stop-confirm')`);
  assert.equal(requests.some(request => request.method === 'runs.stop' && request.params.runId === 'keys-run'), false, 'Stop waits for confirmation');
  await js(`[...document.querySelectorAll('.stop-confirm button')].find(b => b.textContent === 'Keep running').click()`);

  // Ctrl+K and Escape, Ctrl+J, Ctrl+B, Ctrl+N and Ctrl+W.
  await js(`document.querySelector('.editor-main').focus()`);
  press('K', 'ctrl');
  await until(`!!document.querySelector('dialog.command-palette[open]')`);
  press('Escape');
  await until(`!document.querySelector('dialog[open]')`);
  // Typing > in the palette lists every shortcut from the same registry (it replaced Help > Keyboard shortcuts in RD-04).
  press('K', 'ctrl');
  await until(`!!document.querySelector('dialog.command-palette[open] input')`);
  await js(`{ const input = document.querySelector('dialog.command-palette input');
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(input, '>');
    input.dispatchEvent(new Event('input', { bubbles: true })); }`);
  await until(`document.querySelectorAll('.palette-option kbd').length >= 19`);
  await new Promise(resolve => setTimeout(resolve, 300));
  await shot('keyboard-shortcuts.png');
  press('Escape');
  await until(`!document.querySelector('dialog[open]')`);
  // RD-05: no bottom panel, so Ctrl+J does nothing.
  press('J', 'ctrl');
  assert.equal(await js(`!!document.querySelector('.bottom-panel')`), false);
  press('B', 'ctrl');
  await until(`${sidebar} === ${!sidebarBefore}`);
  press('B', 'ctrl');
  await until(`${sidebar} === ${sidebarBefore}`);
  press('N', 'ctrl');
  await until(`!!document.querySelector('.new-run, form[aria-label="New run"], [aria-label="New run form"]') || document.querySelector('main h1')?.textContent === 'New run'`);

  await js("document.querySelector('.rc-rail [data-section=home]').click()");
  await until("document.querySelector('.launch-recent .launch-link')");
  await js("document.querySelector('.launch-recent .launch-link').click()");
  await until("document.querySelector('.runs-list')");
  runs.splice(runs.indexOf(run), 1);
  delete journals['keys-run'];
  await js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
  await until(`!document.querySelector('[data-run-id="keys-run"]')`);
  await js(`document.querySelector('[data-run-id="second-run"]').click()`);
  await until(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === 'Second independent run'`);
};
