const assert = require('node:assert/strict');

// Palette results keep their identity: each saved crew opens itself, each agent is shown in the library,
// and the focused thread row expands through the registry.
module.exports = async function paletteIdentityWalkthrough({ js, until, key, requests, runs, crewDelays, setCatalog, emit, shot }) {
  setCatalog({ crewIds: ['sales', 'support'], agentIds: ['analyst', 'writer'], agentModels: [] });
  const type = text => js(`(() => { const input = document.activeElement;
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(input, ${JSON.stringify(text)});
    input.dispatchEvent(new Event('input', { bubbles: true })); })()`);
  async function choose(text, id, from = '.editor-main') {
    if (from) await js(`document.querySelector('${from}').focus()`); // Ctrl+K does not fire from a form control.
    await key('k', true);
    await until(`document.querySelector('dialog.command-palette[open] input') === document.activeElement`);
    await type(text);
    await until(`!!document.getElementById(${JSON.stringify(id)})`);
    await js(`document.getElementById(${JSON.stringify(id)}).click()`);
    await until(`!document.querySelector('dialog[open]')`);
  }
  const savedCrew = `document.querySelector('.crew-setup select[aria-label="Saved crew"]')?.value`;
  const current = `[...document.querySelectorAll('.crew-library-row[aria-current=true]')].map(row => row.dataset.agentId).join()`;

  await js(`document.querySelector('.runs-list-head .rc-btn').focus()`);
  for (const crew of ['support', 'sales']) {
    await choose(crew, 'palette-crew_' + crew);
    await until(`document.querySelector('.crew-setup h1')?.textContent === 'Crew setup' && ${savedCrew} === '${crew}'`);
    assert.equal(await js(`document.querySelector('input[aria-label="Crew name"]').value`), crew);
    assert.equal(requests.filter(request => request.method === 'crews.get').at(-1).params.crewId, crew);
    assert.equal(await js(`document.activeElement.getAttribute('aria-label')`), 'Saved crew');
  }
  // Two selections whose loads finish in reverse order: the later selection wins, and focus follows it once loaded.
  Object.assign(crewDelays, { support: 400, sales: 20 });
  await choose('support', 'palette-crew_support');
  await choose('sales', 'palette-crew_sales');
  const loads = requests.filter(request => request.method === 'crews.get').slice(-2);
  assert.deepEqual(loads.map(load => load.params.crewId), ['support', 'sales']);
  for (const start = Date.now(); !loads.every(load => load.answered);) {
    assert.ok(Date.now() - start < 5000, 'both crew loads finish');
    await new Promise(resolve => setTimeout(resolve, 20));
  }
  await until(`${savedCrew} === 'sales' && document.activeElement.getAttribute('aria-label') === 'Saved crew'`);
  assert.equal(await js(savedCrew), 'sales', 'a slower earlier load does not replace the latest selection');
  assert.equal(await js(`document.querySelector('input[aria-label="Crew name"]').value`), 'sales');
  assert.equal(await js(`document.activeElement.getAttribute('aria-label')`), 'Saved crew');
  // A newer agent choice supersedes a crew that is still loading.
  await choose('support', 'palette-crew_support');
  await choose('analyst', 'palette-agent_analyst');
  await new Promise(resolve => setTimeout(resolve, 600));
  assert.equal(await js(savedCrew), 'sales', 'the slow crew load was dropped');
  assert.equal(await js(`document.querySelector('[aria-label="Edit analyst"]')?.getAttribute('aria-pressed')`), 'true');
  assert.equal(await js(`document.activeElement.dataset.agentId`), 'analyst', 'focus stays on the newer choice');
  for (const crew of ['support', 'sales']) delete crewDelays[crew];

  // A pending save owns the form: a palette choice made meanwhile waits for it, so no edit can be made and then marked clean.
  const mode = value => js(`[...document.querySelectorAll('[aria-label="Mode"] button')].find(b => b.textContent.toLowerCase() === '${value}').click()`);
  const locked = `document.querySelector('.crew-fields').disabled`;
  crewDelays.save = 400;
  for (const [choice, id] of [['writer', 'palette-agent_writer'], ['support', 'palette-crew_support']]) {
    await mode(choice === 'writer' ? 'huddle' : 'delegation');
    await js(`document.querySelector('[aria-label="Save crew"]').click()`);
    await until(locked);
    await choose(choice, id);
    assert.equal(await js(locked), true, 'the form stays locked while the save is pending (' + choice + ')');
    await until(`!${locked}`);
    assert.match(requests.filter(request => request.method === 'crews.save').at(-1).params.yaml,
      choice === 'writer' ? /mode: huddle/ : /mode: delegation/, 'the save wrote the edit made before it');
    if (choice === 'writer') await until(`${current} === 'writer' && ${savedCrew} === 'sales'`);
    else await until(`${savedCrew} === 'support'`);
  }
  delete crewDelays.save;
  await choose('sales', 'palette-crew_sales');
  await until(`${savedCrew} === 'sales'`);
  // writer is not in the sales roster: the library shows it. analyst is the main agent: it is also selected for editing.
  await choose('writer', 'palette-agent_writer');
  await until(`${current} === 'writer' && document.activeElement.dataset.agentId === 'writer'`);
  assert.equal(await js(savedCrew), 'sales', 'choosing an agent keeps the open crew');
  await choose('analyst', 'palette-agent_analyst');
  await until(`${current} === 'analyst' && document.activeElement.dataset.agentId === 'analyst'`);
  assert.equal(await js(`document.querySelector('[aria-label="Edit analyst"]').getAttribute('aria-pressed')`), 'true');
  await shot('palette-agent-selected.png');

  // A participant recorded in a run but absent from the saved agents is shown in that run's crew.
  const second = runs.find(run => run.runId === 'second-run');
  Object.assign(second, { agents: [
    { agentId: 'reviewer', name: 'Reviewer', runtime: 'codex', kind: 'cli', state: 'idle', writes: false }] });
  await js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
  const card = `document.querySelector('.run-participant[aria-label="Participant · Reviewer"]')`;
  for (const layout of ['workbench', 'native']) {
    if (layout === 'native') {
      await choose('>native', 'palette-command_layout_native');
      await until(`!!document.querySelector('nav[aria-label="Navigation pane"]')`);
    }
    await choose('reviewer', 'palette-agent_reviewer');
    await until(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === 'Second independent run' && document.activeElement === ${card}`);
    assert.match(await js(`${card}.textContent`), /Reviewer[\s\S]*Took part in this run · codex · cli\. Not a saved agent\.[\s\S]*Idle/, layout);
    if (layout === 'workbench')
      assert.equal(await js(`document.querySelector('.crew-row[aria-current=true]')?.dataset.agentId`), 'reviewer');
    await new Promise(resolve => setTimeout(resolve, 300)); // Let the closed palette leave the composited frame.
    await shot('palette-participant-' + layout + '.png');
  }
  await js(`${card}.querySelector('button').click()`);
  await until(`!document.querySelector('.run-participant')`);
  await choose('>workbench', 'palette-command_layout_workbench');
  await until(`!!document.querySelector('.run-frame-head')`);
  delete second.agents;
  await js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);

  // Expand the focused thread row from the palette, then collapse it again.
  await until(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === 'Second independent run' && !document.querySelector('.crew-row')`);
  // seq 19 sits below the events the run-tabs walkthrough records next, so its history is unchanged.
  emit({ runId: 'second-run', events: [{ seq: 19, type: 'tool.completed', at: new Date().toISOString(), actor: { kind: 'agent', id: 'lead' },
    payload: { turnId: 'palette', toolCallId: 'grep', name: 'Search', ok: true, argsDigest: 'args-digest' } }] });
  // The Workbench conversation says what the tools did (RD-05 part 3).
  const row = `[...document.querySelectorAll('.thread-row')].find(row => row.textContent.includes('Ran 1 search'))`;
  await until(`!!${row}`);
  await js(`${row}.focus()`);
  for (const expanded of ['true', 'false']) {
    await choose('>expand', 'palette-command_thread_expand', null);
    await until(`${row}?.querySelector('button[aria-expanded]').getAttribute('aria-expanded') === '${expanded}'`);
    assert.ok(await js(`document.activeElement === ${row}`), 'focus stays on the row');
  }
};
