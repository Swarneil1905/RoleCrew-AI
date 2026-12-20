const assert = require('node:assert/strict');

// Trace tab (RD-05: what the bottom panel showed): spans, run checks, a 10,000-event journal with a type filter, and the
// loading, error and empty states of each view.
module.exports = async function panelWalkthrough({ js, until, runs, journals, faults, requests, emit, shot }) {
  const label = { Trace: 'Spans' };
  const tab = async name => {
    if (await js(`document.querySelector('#Run-inspector')?.getAttribute('aria-selected') !== 'true'`)) await js(`document.querySelector('#Run-inspector').click()`);
    await until(`!!document.querySelector('.run-frame-trace-views')`);
    await js(`[...document.querySelectorAll('.run-frame-trace-views button')].find(b => b.textContent === ${JSON.stringify(label[name] || name)}).click()`);
  };
  const body = `document.querySelector('#Run-body')?.textContent`;
  const runTab = `document.querySelector('.run-frame-head [role=tab][aria-selected=true]')?.textContent`;
  const openRun = async (id, title) => {
    await js(`document.querySelector('[data-run-id="${id}"]').click()`);
    await until(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === ${JSON.stringify(title)}`);
  };
  await until(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === 'Second independent run'`);
  assert.equal(await js(`!!document.querySelector('.bottom-panel')`), false, 'v0.3 has no bottom panel');

  // Spans: the run's spans in the Inspector, under the Trace tab.
  await tab('Trace');
  await until(`${runTab} === 'Trace' && document.querySelectorAll('.span-list button').length === 3`);
  await js(`document.querySelector('#Run-thread').click()`);
  await until(`${runTab} === 'Crew'`);

  // Checks: the five run checks with their status words.
  await tab('Checks');
  await until(`document.querySelectorAll('.run-checks li').length === 5`);
  assert.deepEqual(await js(`[...document.querySelectorAll('.run-checks li')].map(li => li.querySelector('.check-status').textContent + ' ' + li.querySelector('strong').textContent)`),
    ['pass Single writer per worktree', 'warn Budget under limit', 'warn Reviewer has not run', 'pass No loop or stall', 'pass Core connection']);

  // A run whose journal arrives slowly, then holds 10,000 events.
  const at = '2026-11-27T16:00:00Z';
  journals['panel-run'] = Array.from({ length: 10000 }, (_, i) => i % 10 === 9
    ? { seq: i + 1, at, type: 'rolecrew.workspace.lease_released', payload: { agentId: 'nobody' }, actor: { kind: 'system' } }
    : { seq: i + 1, at, type: 'rolecrew.agent.state_changed', payload: { agentId: 'lead', state: 'working' }, actor: { kind: 'agent', id: 'lead' } });
  faults['panel-run'] = { subscribe: 'slow', spans: 'slow' };
  runs.push({ runId: 'panel-run', crewId: 'ollama:test-model', goal: 'Panel states', state: 'running', lastSeq: 10000, budgetUsd: '0', spentUsd: '0' });
  await js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
  await until(`!!document.querySelector('[data-run-id="panel-run"]')`);
  await openRun('panel-run', 'Panel states');
  await tab('Events');
  await until(`${body}.includes('Loading events…')`);
  await tab('Trace');
  await until(`${body}.includes('Loading trace…')`);
  await shot('panel-loading.png');
  await tab('Events');
  const started = Date.now();
  await until(`document.querySelector('.panel-events-viewport')?.getAttribute('aria-rowcount') === '10000'`);
  assert.ok(Date.now() - started < 4000, 'a 10,000-event journal loads promptly');
  assert.ok(await js(`document.querySelectorAll('.panel-event').length`) < 80, 'only visible events are rendered');
  await js(`(() => { const v = document.querySelector('.panel-events-viewport'); v.scrollTop = v.scrollHeight; v.dispatchEvent(new Event('scroll')); })()`);
  await until(`[...document.querySelectorAll('.panel-event')].some(row => row.textContent.startsWith('#10000'))`);
  await js(`(() => { const el = document.querySelector('[aria-label="Filter events by type"]');
    Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value').set.call(el, 'rolecrew.workspace.lease_released');
    el.dispatchEvent(new Event('change', { bubbles: true })); })()`);
  await until(`document.querySelector('.panel-events-viewport').getAttribute('aria-rowcount') === '1000'`);
  assert.ok(await js(`[...document.querySelectorAll('.panel-event')].every(row => row.textContent.includes('lease_released'))`));
  await shot('panel-events-10000.png');

  // Errors: the journal and the trace both fail, then recover through Retry.
  faults['panel-run'] = { subscribe: 'fail', spans: 'fail' };
  await openRun('second-run', 'Second independent run');
  await openRun('panel-run', 'Panel states');
  await tab('Events');
  await until(`${body}.includes('Couldn’t read this run’s events. Journal unavailable')`);
  await tab('Checks');
  await until(`${body}.includes('Couldn’t read this run’s events')`);
  await tab('Trace');
  await until(`${body}.includes('Trace unavailable')`);
  await shot('panel-error.png');
  delete faults['panel-run'];
  await js(`document.querySelector('#Run-body [role=alert] button').click()`);
  await until(`document.querySelectorAll('.span-list button').length === 3`);
  await tab('Events');
  await js(`document.querySelector('#Run-body [role=alert] button').click()`);
  await until(`document.querySelector('.panel-events-viewport')?.getAttribute('aria-rowcount') === '10000'`);

  // Empty: a run with no events and no spans yet.
  journals['panel-run'] = [];
  faults['panel-run'] = { spans: 'empty' };
  Object.assign(runs.find(run => run.runId === 'panel-run'), { lastSeq: 0 });
  await js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
  await openRun('second-run', 'Second independent run');
  await openRun('panel-run', 'Panel states');
  await tab('Events');
  await until(`${body}.includes('No events recorded.')`);
  await tab('Trace');
  await until(`${body}.includes('No spans recorded.')`);
  await tab('Checks');
  await until(`document.querySelectorAll('.run-checks li').length === 5`);
  await shot('panel-empty.png');

  delete faults['panel-run'];
  delete journals['panel-run'];
  runs.splice(runs.findIndex(run => run.runId === 'panel-run'), 1);
  await openRun('second-run', 'Second independent run');
  await js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
  await until(`!document.querySelector('[data-run-id="panel-run"]')`);
  await openRun('second-run', 'Second independent run');
  await tab('Output');
  assert.equal(requests.some(request => request.method === 'approvals.decide' && request.params.approvalId?.startsWith('panel')), false);
};
