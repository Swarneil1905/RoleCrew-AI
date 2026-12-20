const assert = require('node:assert/strict');

// Full Inspector tab: six summary stats, a virtualized 1,000-span tree with a timeline, arrow/expand/Enter keys, readable
// attribute keys, the run checks it shares with the bottom panel, and the exact-span link from the panel's Trace tab.
module.exports = async function inspectorWalkthrough({ js, until, runs, bigSpans, contents, shot }) {
  const press = (keyCode, ...modifiers) => { for (const type of ['keyDown', 'keyUp']) contents.sendInputEvent({ type, keyCode, modifiers }); };
  const start = Date.parse('2026-11-28T09:00:00Z');
  const iso = ms => new Date(start + ms).toISOString();
  const spans = [];
  for (let turn = 0; turn < 10; turn++) {
    const turnId = 'turn-' + turn;
    spans.push({ spanId: turnId, parentSpanId: null, name: 'invoke_agent', startedAt: iso(turn * 30000), endedAt: iso(turn * 30000 + 29000),
      attributes: [{ key: 'gen_ai.agent.name', value: turn % 2 ? 'Researcher' : 'Lead' }], events: [] });
    for (let i = 0; i < 99; i++) spans.push({ spanId: turnId + '-chat-' + i, parentSpanId: turnId, name: i % 3 ? 'chat' : 'execute_tool',
      startedAt: iso(turn * 30000 + i * 250), endedAt: iso(turn * 30000 + i * 250 + 200),
      attributes: i % 3 ? [{ key: 'gen_ai.request.model', value: 'qwen3:14b' }, { key: 'gen_ai.usage.input_tokens', value: '100' },
        { key: 'gen_ai.usage.output_tokens', value: '1688' }, { key: 'rolecrew.cost.usd', value: '0.001' }]
        : [{ key: 'gen_ai.tool.name', value: 'read_file' }], events: [{ seq: turn * 100 + i + 1, type: 'message.completed', at: iso(turn * 30000 + i * 250 + 200) }] });
  }
  bigSpans.splice(0, bigSpans.length, ...spans);
  runs.push({ runId: 'big-run', crewId: 'ollama:test-model', goal: 'Thousand spans', state: 'awaiting_approval', lastSeq: 0, pendingApprovals: 1,
    budgetUsd: '5.00', spentUsd: '0.66' });
  await js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
  await until(`!!document.querySelector('[data-run-id="big-run"]')`);
  await js(`document.querySelector('[data-run-id="big-run"]').click()`);
  await until(`document.querySelector('.run-heading h1')?.textContent === 'Thousand spans'`);
  await js(`document.querySelector('#Run-inspector').click()`);
  const loaded = Date.now();
  await until(`document.querySelectorAll('.span-list [role=treeitem]').length > 10`);
  assert.ok(Date.now() - loaded < 4000, '1,000 spans load promptly');

  // Header: title, short run id, state, the two actions and the six stats (UI-56).
  assert.match(await js(`document.querySelector('.inspector-title').textContent`), /^Thousand spans[\s\S]*big-run[\s\S]*Waiting for you$/);
  assert.deepEqual(await js(`[...document.querySelectorAll('.run-inspector header button')].map(b => b.textContent)`),
    ['Replay with fake agents', 'Export transcript']);
  assert.deepEqual(await js(`[...document.querySelectorAll('.inspector-stats > div')].map(d => d.querySelector('dt').textContent + '=' + d.querySelector('dd').textContent)`),
    ['Duration=4m 59s', 'Turns=10', 'Agents=2', 'Tokens=1.2M', 'Cost=$0.66', 'Open approvals=1']);
  assert.ok(await js(`document.querySelectorAll('.span-list [role=treeitem]').length`) < 60, 'only visible spans are rendered');

  // Keyboard: arrows move, Left collapses and goes to the parent, Right expands and enters, End reaches the last span.
  await js(`document.querySelector('.span-list [role=treeitem]').focus()`);
  const active = `document.activeElement?.dataset.spanId`;
  press('Down');
  await until(`${active} === 'turn-0-chat-0'`);
  press('Left');
  await until(`${active} === 'turn-0'`);
  press('Left');
  await until(`document.querySelector('[data-span-id="turn-0"]').getAttribute('aria-expanded') === 'false'`);
  press('Down');
  await until(`${active} === 'turn-1'`);
  press('Up');
  press('Right');
  await until(`document.querySelector('[data-span-id="turn-0"]').getAttribute('aria-expanded') === 'true'`);
  press('Right');
  await until(`${active} === 'turn-0-chat-0'`);
  const scrolled = Date.now();
  press('End');
  await until(`${active} === 'turn-9-chat-98'`);
  assert.ok(Date.now() - scrolled < 2000, 'End reaches span 1,000 promptly');
  assert.equal(await js(`document.activeElement.getAttribute('aria-selected')`), 'true');
  press('Up');
  await until(`${active} === 'turn-9-chat-97'`);
  press('Return');
  await until(`document.activeElement === document.querySelector('.span-details')`);

  // Long attribute keys stay whole and never run into their values.
  assert.deepEqual(await js(`(() => {
    const dt = [...document.querySelectorAll('.span-attributes dt')].find(d => d.textContent === 'gen_ai.usage.output_tokens');
    const dd = dt.nextElementSibling;
    return [dt.scrollWidth <= dt.clientWidth + 1, dt.getBoundingClientRect().right <= dd.getBoundingClientRect().left, dd.textContent];
  })()`), [true, true, '1688']);
  await shot('inspector-1000.png');

  // The checks under the span list match the bottom panel's Checks tab exactly.
  await until(`document.querySelectorAll('.span-table .inspector-checks .run-checks li').length === 5`);
  const footer = await js(`[...document.querySelectorAll('.inspector-checks .run-checks li')].map(li => li.textContent)`);
  await js(`document.querySelector('#Panel-Checks').click()`);
  await until(`document.querySelectorAll('.bottom-panel .run-checks li').length === 5`);
  assert.deepEqual(await js(`[...document.querySelectorAll('.bottom-panel .run-checks li')].map(li => li.textContent)`), footer);

  // The panel's Trace opens the exact span in this tree, expanding its collapsed parent first.
  await js(`document.querySelector('[data-span-id="turn-9"]')?.focus()`);
  await js(`document.querySelector('#Run-thread').click()`);
  await js(`document.querySelector('#Panel-Trace').click()`);
  await until(`!!document.querySelector('.panel-trace tr[data-span-id="turn-9-chat-98"] button')`);
  await js(`document.querySelector('.panel-trace tr[data-span-id="turn-9-chat-98"] button').click()`);
  await until(`document.activeElement?.dataset.spanId === 'turn-9-chat-98' && document.activeElement.getAttribute('aria-selected') === 'true'`);
  await js(`document.querySelector('#Panel-Output').click()`);
  runs.splice(runs.findIndex(run => run.runId === 'big-run'), 1);
  bigSpans.length = 0;
  await js(`document.querySelector('.editor-tabs [aria-selected=true]').focus()`);
  await js(`document.activeElement.dispatchEvent(new KeyboardEvent('keydown', { key: 'w', ctrlKey: true, bubbles: true, cancelable: true }))`);
  await js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
  await until(`!document.querySelector('[data-run-id="big-run"]')`);
  await js(`document.querySelector('[data-run-id="second-run"]').click()`);
  await until(`document.querySelector('.run-heading h1')?.textContent === 'Second independent run'`);
};
