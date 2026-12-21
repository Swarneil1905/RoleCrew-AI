const assert = require('node:assert/strict');

// Run header budget meter (warning at 50%, danger at 90%) and per-connection health, each opening its
// detail; keyboard use; and right-to-left collapse into a More menu instead of wrapping. RD-05 moved the run's branch,
// state and crew out of the bar: the header shows the state and crew, and Changes the branch.
module.exports = async function statusWalkthrough({ js, until, runs, win, contents, shot }) {
  const ids = `[...document.querySelectorAll('.status-bar > [data-status]')].map(b => b.dataset.status).join()`;
  const status = id => id === 'budget' ? `document.querySelector('.run-frame-meta [data-status=budget]')` : `document.querySelector('.status-bar > [data-status=${id}]')`;
  const runTab = `document.querySelector('.run-frame-head [role=tab][aria-selected=true]')?.textContent`;
  const second = runs.find(run => run.runId === 'second-run');
  const refresh = () => js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
  const press = keyCode => { for (const type of ['keyDown', 'char', 'keyUp']) contents.sendInputEvent({ type, keyCode }); };
  const before = win.getSize();
  win.setSize(1280, 800);
  await until(`innerWidth <= 1280 && innerWidth > 1200`);
  Object.assign(second, { worktreeBranch: 'rolecrew/second-run/lead', budgetUsd: '5.00', spentUsd: '0.84', agents: [
    { agentId: 'lead', name: 'Lead', runtime: 'ollama', kind: 'model', state: 'running', writes: true },
    { agentId: 'reviewer', name: 'Reviewer', runtime: 'codex', kind: 'cli', state: 'idle', writes: false },
    { agentId: 'analyst', name: 'Analyst', runtime: 'ollama', kind: 'model', state: 'idle', writes: false }] });
  await refresh();
  await until(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === 'Second independent run' && ${status('budget')}?.textContent.includes('$0.84 / $5.00')`);
  await until(`${status('health')}?.dataset.health === 'ready'`);
  assert.equal(await js(ids), 'health', 'the Workbench bar leaves the budget to the header');
  assert.ok(await js(`document.querySelector('.status-bar').offsetHeight <= 32`), 'the status bar stays one line');
  assert.match(await js(`document.querySelector('.status-bar').innerText`),
    /Core[\s\S]*Ollama[\s\S]*Anthropic[\s\S]*Codex/);
  const meta = await js(`document.querySelector('.run-frame-meta')?.textContent`);
  assert.match(String(meta), /^(Single agent|.+ crew)\b/, 'the header has the crew: ' + meta);
  assert.equal(await js(`${status('health')}.textContent`), 'Core connectedOllama reachableAnthropic reachableCodex unreachable');
  await shot('status-bar-1280.png');

  // Budget thresholds.
  for (const [spent, level] of [['0.84', 'ok'], ['2.50', 'warning'], ['4.49', 'warning'], ['4.50', 'danger'], ['5.00', 'danger']]) {
    second.spentUsd = spent;
    await refresh();
    await until(`${status('budget')}?.querySelector('.budget-meter').classList.contains('budget-${level}')`);
  }

  // Each item opens its detail.
  // Keyboard: the budget item takes focus and Enter opens the Ledger at its spend section.
  await js(`${status('budget')}.focus()`);
  press('Enter');
  await until(`${runTab}?.startsWith('Plan') && document.activeElement?.id === 'ledger-spend-by-agent'`);
  assert.equal(await js(`[...document.querySelectorAll('.status-bar > button')].every(b => b.tabIndex === 0 && (b.getAttribute('aria-label') || b.textContent))`), true);
  await js(`${status('health')}.click()`);
  await until(`document.querySelector('main h1')?.textContent === 'Models'`);
  await js(`document.querySelector('[aria-label="Runs"]').click()`);
  await until(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === 'Second independent run'`);
  await js(`document.querySelector('#Run-thread').click()`);

  const switchLayout = name => js(`[...document.querySelectorAll('.rc-titlebar button')].find(b => b.textContent === '${name}').click()`);
  await switchLayout('Native');
  const nativeItems = 'branch,state,crew,budget,health';
  await until(`${ids} === '${nativeItems}'`);
  // Narrow (300% zoom at 1000 px, about 330 CSS px): items collapse from the right into More, and the bar still does not wrap.
  win.setSize(1000, 800);
  contents.setZoomFactor(3);
  await until(`innerWidth < 360 && !!document.querySelector('.status-more')`);
  const shown = (await js(ids)).split(',').filter(Boolean);
  assert.ok(shown.length < 5 && shown.join() === nativeItems.split(',').slice(0, shown.length).join(), 'right items go first: ' + shown);
  assert.ok(await js(`document.querySelector('.status-bar').offsetHeight <= 64`), 'one line at 300%');
  await js(`document.querySelector('.status-more > button').click()`);
  await until(`document.activeElement?.getAttribute('role') === 'menuitem'`);
  const hidden = await js(`[...document.querySelectorAll('.status-menu [data-status]')].map(b => b.dataset.status)`);
  assert.equal(hidden.at(-1), 'health', 'health is in the overflow menu');
  await new Promise(resolve => setTimeout(resolve, 300)); // Let the open menu reach the composited frame.
  await shot('status-bar-overflow.png');
  await js(`document.activeElement.dispatchEvent(new KeyboardEvent('keydown', { key: 'End', bubbles: true }))`);
  assert.equal(await js(`document.activeElement.dataset.status`), 'health');
  await js(`document.activeElement.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }))`);
  await until(`!document.querySelector('.status-menu') && document.activeElement === document.querySelector('.status-more > button')`);
  contents.setZoomFactor(1);
  win.setSize(1280, 800);
  await until(`innerWidth > 1200 && !document.querySelector('.status-more')`);
  await switchLayout('Workbench');
  await until(`${ids} === 'health' && !!${status('budget')}`);
  win.setSize(...before);
};
