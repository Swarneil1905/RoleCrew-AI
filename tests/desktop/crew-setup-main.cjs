const assert = require('node:assert/strict');
const fs = require('node:fs');
const { app } = require('electron');
const { desktopSupervisor } = require('../../src/app/main/spawn-core.cjs');
const { startShell, setProtocolClient } = require('../../src/app/main/index.cjs');
const supervisor = desktopSupervisor(app, setProtocolClient);
app.once('browser-window-created', (_, window) => {
  window.webContents.once('did-finish-load', async () => {
    const js = value => window.webContents.executeJavaScript(value).catch(error => { throw new Error(error.message + ' <- ' + String(value).slice(0, 140)); });
    const until = async expression => {
      for (let i = 0; i < 500; i++) {
        if (await js('Boolean(' + expression + ')')) return;
        await new Promise(resolve => setTimeout(resolve, 40));
      }
      throw new Error('Timed out waiting for ' + expression + '\n' + await js('document.body.innerText'));
    };
    const field = label => `document.querySelector('[aria-label="${label}"]')`;
    const savedCrewOption = field('Saved crew') + `?.querySelector('option[value="setup-test"]')`;
    const click = label => js(field(label) + '.click()');
    const set = (label, value) => js(`{
      const el=${field(label)};
      Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el),'value').set.call(el,${JSON.stringify(value)});
      el.dispatchEvent(new Event(el.tagName==='SELECT'?'change':'input',{bubbles:true}));
    }`);
    const mode = name => js(`[...document.querySelectorAll('[aria-label="Mode"] button')].find(b => b.textContent.toLowerCase() === '${name}').click()`);
    const key = async keyCode => { window.webContents.sendInputEvent({ type: 'keyDown', keyCode }); window.webContents.sendInputEvent({ type: 'keyUp', keyCode });
      await new Promise(resolve => setTimeout(resolve, 60)); };
    const focused = () => js("document.activeElement.getAttribute('aria-label')");
    try {
      await until("document.querySelector('.status-bar')?.textContent.includes('Core connected')");
      await js("document.querySelector('.launch-recent .launch-link').click()");
      await until("document.querySelector('.runs-list-head .rc-btn')");
      await js("document.querySelector('.runs-list-head .rc-btn').click()");
      await until("[...document.querySelectorAll('.launch-choices button')].some(card => card.getAttribute('aria-label') === 'Analyst debate')");
      // UI-57: Edit crew opens the chosen crew in Crew setup.
      await js("[...document.querySelectorAll('.launch-choices button')].find(card => card.getAttribute('aria-label') === 'Analyst debate').click()");
      await js("[...document.querySelectorAll('.new-run button')].find(b => b.textContent === 'Edit crews').click()");
      await until("document.querySelector('[aria-label=\"Crew name\"]')?.value === 'analyst-debate'");
      await until(savedCrewOption);
      await set('Saved crew', 'setup-test');
      await until(field('Edit setup-lead'));
      await click('Edit setup-lead');
      // UI-43: the header strip, library rows and curved edges come from the crew.
      assert.match(await js("document.querySelector('.crew-strip').textContent"), /Delegation: setup-lead decides[\s\S]*One writer: setup-lead/);
      assert.equal(await js("document.querySelectorAll('.crew-edges path').length"), 1);
      assert.match(await js("document.querySelector('[data-agent-id=\"setup-lead\"]').textContent"), /setup-lead[\s\S]*Local/);
      // UI-43: a row outside the crew shows the model from its agent file, or says none is set. Neither guesses a provider.
      const row = id => js(`document.querySelector('[data-agent-id="${id}"]').textContent`);
      assert.match(await row('setup-reviewer'), /custom-model/);
      assert.match(await row('setup-reference-0'), /No model set/);
      assert.doesNotMatch(await row('setup-reviewer'), /Local|API|CLI/);
      assert.equal(await js(field('Use in new run') + '.disabled'), false);
      await click('Use in new run');
      await until("document.querySelector('.new-run .launch-choices [aria-checked=true]')?.getAttribute('aria-label') === 'setup-test'");
      await click('Crews');
      await until(field('Edit setup-lead'));
      // UI-42: a card shows only its agent's settings; empty canvas or Crew settings shows only the crew's.
      assert.equal(await js(field('Crew token budget') + ' === null'), true);
      await set('Instructions', 'Check the data.');
      await set('Runtime', 'ollama');
      await js("document.querySelector('.crew-viewport').dispatchEvent(new MouseEvent('click', { bubbles: true }))");
      await until(field('Crew token budget'));
      assert.equal(await js(field('Instructions') + ' === null'), true);
      await set('Crew token budget', '12400');
      await set('Autonomy', 'approve-everything');
      await mode('huddle');
      await set('Speaker selection', 'model-selected');
      await set('Maximum rounds', '4');
      await set('Who can complete the huddle', 'setup-lead');
      await mode('delegation');
      assert.equal(await js(field('Speaker selection') + ' === null'), true);
      await mode('huddle');
      assert.equal(await js(field('Speaker selection') + '.value'), '');
      assert.equal(await js(field('Maximum rounds') + '.value'), '');
      assert.equal(await js(field('Who can complete the huddle') + '.value'), '');
      await set('Who can complete the huddle', 'setup-analyst');
      // QA-11: Make main and Remove show only on the selected card.
      assert.equal(await js(field('Remove setup-analyst') + ' === null'), true);
      await click('Edit setup-analyst');
      assert.equal(await js(field('Remove setup-analyst') + ' !== null'), true);
      assert.equal(await js("[...document.querySelectorAll('.crew-inspector-actions button')].map(b => b.textContent).join()"), 'Make main agent,Remove from crew');
      await click('Remove setup-analyst');
      assert.equal(await js(field('Who can complete the huddle') + '.selectedOptions[0].textContent'), 'setup-analyst (removed from roster)');
      await click('Add setup-analyst as subagent');
      await click('Crew settings');
      assert.equal(await js(field('Who can complete the huddle') + '.selectedOptions[0].textContent'), 'setup-analyst');
      await set('Maximum rounds', '2');
      await set('Speaker selection', 'rule-based');
      await click('Add setup-reviewer as subagent');
      await set('Write access', 'write');
      await set('Worktree', 'review');
      // Inspector fields: crew settings are saved with the crew.
      await click('Crew settings');
      await set('Crew budget (USD)', '5');
      await set('Checks to run before accept', 'dotnet test\nnpm run lint');
      // Two writers in one worktree: the message names both agents and the fix.
      await click('Edit setup-reviewer');
      await set('Worktree', 'main');
      await until("document.querySelector('[aria-label=\"Validation summary\"]')?.textContent.includes('Two agents can write worktree')");
      assert.match(await js("document.querySelector('[aria-label=\"Validation summary\"]').textContent"), /setup-lead, setup-reviewer\. Set setup-reviewer to Read only/);
      await set('Worktree', 'review');
      await until("!document.querySelector('[aria-label=\"Validation summary\"]')");
      // Edges are named and labelled from the crew.
      const edges = () => js("[...document.querySelectorAll('.crew-edge')].map(e => e.getAttribute('aria-label'))");
      // QA-11: each label comes from the subagent's role.
      assert.deepEqual(await edges(), ['setup-lead to setup-analyst: analyses', 'setup-lead to setup-reviewer: reviews']);
      await mode('delegation');
      assert.deepEqual(await edges(), ['setup-lead to setup-analyst: delegates analysis', 'setup-lead to setup-reviewer: reviews diff']);
      await mode('huddle');
      await click('Crew settings');
      await set('Maximum rounds', '2');
      await set('Speaker selection', 'rule-based');
      await set('Who can complete the huddle', 'setup-analyst');
      assert.equal(await js("[...document.querySelectorAll('.crew-card')].every(card => card.getAttribute('aria-label'))"), true);
      // Pan, zoom and Fit: buttons, Ctrl+wheel and arrow keys on the canvas move the view.
      const view = () => js("document.querySelector('.crew-stage').style.transform");
      const zoom = () => js(field('Zoom level') + '.textContent');
      await click('Zoom in');
      assert.equal(await zoom(), '110%');
      await click('Zoom out'); await click('Zoom out');
      assert.equal(await zoom(), '90%');
      await js("document.querySelector('.crew-viewport').dispatchEvent(new WheelEvent('wheel', { deltaY: -100, ctrlKey: true, bubbles: true, cancelable: true }))");
      assert.equal(await zoom(), '100%');
      const before = await view();
      await js("document.querySelector('.crew-viewport').focus()");
      await key('Right');
      assert.notEqual(await view(), before, 'arrow keys pan the canvas');
      // Dragging empty canvas pans and keeps the selection; a click with no drag selects the crew.
      await click('Edit setup-lead');
      const pointer = (type, x) => js(`document.querySelector('.crew-viewport').dispatchEvent(new PointerEvent('${type}',
        { clientX: ${x}, clientY: 300, button: 0, pointerId: 1, bubbles: true }))`);
      const dragged = await view();
      await pointer('pointerdown', 700); await pointer('pointermove', 760); await pointer('pointerup', 760);
      assert.notEqual(await view(), dragged, 'dragging empty canvas pans');
      assert.equal(await js(field('Instructions') + ' !== null'), true);
      await pointer('pointerdown', 700); await pointer('pointerup', 701);
      await until(field('Crew token budget'));
      await click('Fit');
      assert.match(await view(), /scale\(/);
      // Keyboard path from the library: focus a row, press Enter, and the agent joins as a subagent.
      await click('Edit setup-reviewer');
      await click('Remove setup-reviewer');
      await js("document.querySelector('[data-agent-id=\"setup-reviewer\"]').focus()");
      await key('Return');
      await until(field('Edit setup-reviewer'));
      await click('Edit setup-reviewer');
      await set('Write access', 'write');
      await set('Worktree', 'review');
      const yamlBefore = fs.readFileSync('.rolecrew/crews/setup-test.yaml', 'utf8');
      await click('Test with fake agents');
      await until("document.querySelector('[aria-label=\"Fake agent results\"]')?.innerText.includes('setup-reviewer')");
      assert.equal(fs.readFileSync('.rolecrew/crews/setup-test.yaml', 'utf8'), yamlBefore);
      assert.equal((await js("window.rolecrew.request('runs.list', {})")).runs.length, 0);
      await click('Save crew');
      await until("[...document.querySelectorAll('main [role=status]')].some(e => e.textContent.includes('Saved'))");
      window.webContents.reload();
      await until("document.querySelector('.status-bar')?.textContent.includes('Core connected')");
      await click('Crews');
      await until(field('Edit crew Bug fix'));
      await click('Edit crew Bug fix');
      await until(savedCrewOption);
      await set('Saved crew', 'setup-test');
      await until(field('Edit setup-lead'));
      await click('Edit setup-lead');
      assert.equal(await js(field('Instructions') + '.value'), 'Check the data.');
      assert.equal(await js(field('Runtime') + '.value'), 'ollama');
      await click('Crew settings');
      assert.equal(await js(field('Crew token budget') + '.value'), '12400');
      assert.equal(await js(field('Maximum rounds') + '.value'), '2');
      assert.equal(await js(field('Who can complete the huddle') + '.value'), 'setup-analyst');
      assert.equal(await js(field('Mode') + ".querySelector('[aria-pressed=true]').textContent"), 'Huddle');
      assert.equal(await js(field('Speaker selection') + '.value'), 'rule-based');
      assert.deepEqual(await Promise.all(['Crew budget (USD)', 'Checks to run before accept'].map(label => js(field(label) + '.value'))),
        ['5', 'dotnet test\nnpm run lint']);
      // Per-member budgets, max turns and Ask me before are not enforced by runs, so the editor does not offer them.
      assert.equal(await js("document.querySelector('[aria-label=\"Max turns\"], [aria-label=\"Ask me before\"]')"), null);
      await click('Edit setup-reviewer');
      assert.equal(await js(field('Write access') + '.value'), 'write');
      assert.equal(await js(field('Worktree') + '.value'), 'review');
      await set('Worktree', 'new-tree');
      fs.appendFileSync('.rolecrew/crews/setup-test.yaml', '# External edit\n');
      await click('Save crew');
      await until("[...document.querySelectorAll('main [role=alert]')].some(e => e.textContent.includes('changed'))");
      assert.match(fs.readFileSync('.rolecrew/crews/setup-test.yaml', 'utf8'), /External edit/);
      await click('Make setup-reviewer main agent');
      assert.equal(await js("document.querySelector('.crew-card[data-main]').dataset.card"), 'setup-reviewer');
      console.log('Crew setup verified');
      await supervisor.stop(); app.exit(0);
    } catch (error) { console.error(error); await supervisor.stop(); app.exit(1); }
  });
});
startShell(supervisor);
