const assert = require('node:assert/strict');

// Grouped runs sidebar: live regrouping from recorded events, the active crew, and the keyboard context menu.
module.exports = async function sidebarWalkthrough({ js, until, key, requests, runs, emit }) {
  const groups = `[...document.querySelectorAll('.run-group')].map(g => g.dataset.group + ' ' + g.querySelectorAll('.run-row').length + ': '
    + [...g.querySelectorAll('.run-row-title')].map(t => t.textContent).join(' | ')).join(' / ')`;
  await until(`${groups} === 'Running 2: Owner-entered test prompt | Second independent run'`);
  const [owner, second] = runs;
  Object.assign(second, { state: 'awaiting_approval', pendingApprovals: 1, crewName: 'Sales crew', agents: [
    { agentId: 'lead', name: 'Lead', runtime: 'ollama', model: 'llama3.2:3b', kind: 'model', state: 'awaiting_approval', writes: true },
    { agentId: 'analyst', name: 'Analyst', runtime: 'ollama', model: 'qwen2.5:7b', kind: 'model', state: 'uncertain', writes: true },
    { agentId: 'reviewer', name: 'Reviewer', runtime: 'codex', kind: 'cli', state: 'idle', writes: false }] });
  emit({ runId: 'second-run', events: [{ seq: 5, type: 'run.state_changed', payload: { from: 'running', to: 'awaiting_approval', reason: 'Approval needed' },
    actor: { kind: 'system' }, at: new Date().toISOString() }] });
  await until(`${groups} === 'Needs you 1: Second independent run / Running 1: Owner-entered test prompt'`);
  assert.equal(await js("!!document.querySelector('.sidebar-crew')"), false);
  const active = '.run-card[data-run-id="second-run"][aria-current="page"]';
  assert.equal(await js(`document.querySelector('${active} .run-card-note')?.textContent`), '1 approval waiting');
  assert.equal(await js(`!!document.querySelector('.run-row[data-run-id="test-run"] .rc-spinner')`), true);
  const crew = await js(`document.querySelector('.run-stage .stage-roster').textContent`);
  assert.match(crew, /Crew · Sales crew/);
  // Two agents on one provider show their own models; an interrupted write awaits reconciliation instead of reading Idle.
  assert.match(crew, /Lead[\s\S]*llama3\.2:3b[\s\S]*ollama[\s\S]*model[\s\S]*Writer/);
  assert.match(crew, /Analyst[\s\S]*qwen2\.5:7b[\s\S]*ollama[\s\S]*Writer/);
  assert.match(crew, /Reviewer[\s\S]*Model unknown[\s\S]*codex[\s\S]*cli/);
  const graph = await js(`document.querySelector('.stage-drawing').getAttribute('aria-label')`);
  assert.match(graph, /Analyst, Needs reconciliation/);
  assert.match(graph, /Reviewer, Idle/);
  // Multiword groups have whitespace-free ids, so each section's accessible name resolves.
  assert.deepEqual(await js(`[...document.querySelectorAll('.run-group')].map(section => {
    const ids = section.getAttribute('aria-labelledby');
    return /\\s/.test(ids) ? 'bad id: ' + ids : document.getElementById(ids)?.textContent; })`), ['Needs you, 1 run', 'Running, 1 run']);
  assert.match(await js(`document.querySelector('[data-run-id="second-run"]').textContent`), /Second independent run, Waiting for you/);

  const row = id => `document.querySelector('[data-run-id="${id}"]')`;
  await js(`${row('second-run')}.focus()`);
  await js(`document.activeElement.dispatchEvent(new KeyboardEvent('keydown', { key: 'F10', shiftKey: true, bubbles: true, cancelable: true }))`);
  await until(`document.activeElement.closest('.run-menu')?.getAttribute('aria-label') === 'Actions for Second independent run'`);
  assert.deepEqual(await js(`[...document.querySelectorAll('.run-menu button')].map(b => b.textContent + (b.disabled ? ' (disabled)' : ''))`),
    ['Open approval', 'Stop run…', 'Open Inspector']);
  await key('Escape');
  await until(`!document.querySelector('.run-menu') && document.activeElement === ${row('second-run')}`);
  await js(`document.activeElement.dispatchEvent(new KeyboardEvent('keydown', { key: 'ContextMenu', bubbles: true, cancelable: true }))`);
  await until(`!!document.querySelector('.run-menu')`);
  // Stop run… presses the run header's Stop, which asks first; Keep running leaves the run alone.
  const stops = requests.filter(r => r.method === 'runs.stop').length;
  await key('ArrowDown');
  await until(`document.activeElement.textContent === 'Stop run…'`);
  await js(`document.activeElement.click()`);
  await until(`!!document.querySelector('.run-frame-title [aria-label="Confirm stop"]')`);
  await js(`[...document.querySelectorAll('.stop-confirm button')].find(b => b.textContent === 'Keep running').click()`);
  await until(`!document.querySelector('.stop-confirm')`);
  assert.equal(requests.filter(r => r.method === 'runs.stop').length, stops, 'the menu does not stop a run without the confirmation');

  await js(`${row('test-run')}.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 80, clientY: 120 }))`);
  await until(`document.activeElement.textContent === 'Pause'`);
  await js(`document.activeElement.click()`);
  // A paused run is still live, so it stays under Running (QA-08); its row says Paused.
  await until(`${row('test-run')}?.textContent.includes('Paused')`);
  assert.equal(await js(groups), 'Needs you 1: Second independent run / Running 1: Owner-entered test prompt');
  assert.deepEqual(requests.filter(r => r.method === 'runs.pause').at(-1).params, { runId: 'test-run' });
  assert.equal(await js(`document.querySelector('.run-frame-title h1').textContent`), 'Second independent run', 'Menu actions do not change the open run');

  // A finished run offers Export transcript and Run again, never Pause or Stop.
  Object.assign(owner, { state: 'completed' });
  // RD-05: the list's Refresh button became the palette's Refresh runs command; run it the way a person would.
  await js(`document.querySelector('.rc-titlebar .rc-command').click()`);
  await until(`!!document.querySelector('dialog.command-palette[open] input')`);
  await js(`{ const input = document.querySelector('dialog.command-palette input');
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(input, '>Refresh runs');
    input.dispatchEvent(new Event('input', { bubbles: true })); }`);
  await until(`document.querySelector('.command-palette [role=option][aria-selected=true]')?.textContent.startsWith('Refresh runs')`);
  await key('Enter');
  await until(`!document.querySelector('dialog[open]')`);
  // With no end reason the core cannot say the goal was met, so the run reads Ended under its own group (QA-08).
  await until(`${row('test-run')}?.textContent.includes('Ended')`);
  assert.match(await js(groups), /Ended 1: Owner-entered test prompt/);
  await js(`${row('test-run')}.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 80, clientY: 120 }))`);
  await until(`document.activeElement.textContent === 'Export transcript'`);
  assert.deepEqual(await js(`[...document.querySelectorAll('.run-menu button')].map(b => b.textContent + (b.disabled ? ' (disabled)' : ''))`),
    ['Export transcript', 'Run again', 'Open Inspector']);
  await js(`document.activeElement.click()`);
  await until(`document.querySelector('.sidebar [role=status]').textContent.includes('saved to transcript.json')`);
  assert.deepEqual(requests.filter(r => r.method === 'runs.export').at(-1).params, { runId: 'test-run' });
  // The menu's Run again opens New run with that goal, with no header button behind it.
  await js(`${row('test-run')}.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 80, clientY: 120 }))`);
  await until(`document.activeElement.textContent === 'Export transcript'`);
  await js(`[...document.querySelectorAll('.run-menu button')].find(b => b.textContent === 'Run again').click()`);
  const draft = "document.querySelector('.launch-form textarea')";
  await until(`${draft}?.getClientRects().length > 0 && ${draft}.value === 'owner-entered test prompt'`);
  await js("document.querySelector('.rc-rail [data-section=home]').click()");
  await until("document.querySelector('.launch-recent .launch-link')");
  await js("document.querySelector('.launch-recent .launch-link').click()");
  await until("document.querySelector('.runs-list')");
  await js(`${row('second-run')}.click()`);
  await until(`document.querySelector('.run-frame-title h1')?.textContent === 'Second independent run'`);

  Object.assign(owner, { state: 'running' });
  Object.assign(second, { state: 'running', pendingApprovals: 0 });
  await js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
  await until(`${groups} === 'Running 2: Owner-entered test prompt | Second independent run'`);
};
