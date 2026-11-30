const assert = require('node:assert/strict');

// Palette results keep their identity: each saved crew opens itself, each agent is shown in the library,
// and the focused thread row expands through the registry.
module.exports = async function paletteIdentityWalkthrough({ js, until, key, requests, runs, crewDelays, setCatalog, emit, shot }) {
  setCatalog({ crewIds: ['sales', 'support'], agentIds: ['analyst', 'writer'] });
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

  await js(`document.querySelector('.editor-tabs [aria-selected=true]').focus()`);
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
  await new Promise(resolve => setTimeout(resolve, 600));
  assert.equal(await js(savedCrew), 'sales', 'a slower earlier load does not replace the latest selection');
  assert.equal(await js(`document.querySelector('input[aria-label="Crew name"]').value`), 'sales');
  assert.equal(await js(`document.activeElement.getAttribute('aria-label')`), 'Saved crew');
  for (const crew of ['support', 'sales']) delete crewDelays[crew];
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
  await js(`document.querySelector('[aria-label="Refresh runs"]').click()`);
  await choose('reviewer', 'palette-agent_reviewer');
  await until(`document.querySelector('.run-heading h1')?.textContent === 'Second independent run'
    && document.querySelector('.crew-row[aria-current=true]')?.dataset.agentId === 'reviewer'`);
  await until(`document.activeElement.matches('.crew-row[data-agent-id="reviewer"]')`);
  delete second.agents;
  await js(`document.querySelector('[aria-label="Refresh runs"]').click()`);

  // Expand the focused thread row from the palette, then collapse it again.
  await until(`document.querySelector('.run-heading h1')?.textContent === 'Second independent run' && !document.querySelector('.crew-row')`);
  // seq 19 sits below the events the run-tabs walkthrough records next, so its history is unchanged.
  emit({ runId: 'second-run', events: [{ seq: 19, type: 'tool.completed', at: new Date().toISOString(), actor: { kind: 'agent', id: 'lead' },
    payload: { turnId: 'palette', toolCallId: 'grep', name: 'Search', ok: true, argsDigest: 'args-digest' } }] });
  const row = `[...document.querySelectorAll('.thread-row')].find(row => row.textContent.includes('1 tool call · Search'))`;
  await until(`!!${row}`);
  await js(`${row}.focus()`);
  for (const expanded of ['true', 'false']) {
    await choose('>expand', 'palette-command_thread_expand', null);
    await until(`${row}?.querySelector('button[aria-expanded]').getAttribute('aria-expanded') === '${expanded}'`);
    assert.ok(await js(`document.activeElement === ${row}`), 'focus stays on the row');
  }
};
