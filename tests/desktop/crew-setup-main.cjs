const assert = require('node:assert/strict');
const fs = require('node:fs');
const { app } = require('electron');
const { desktopSupervisor } = require('../../src/app/main/spawn-core.cjs');
const { startShell, setProtocolClient } = require('../../src/app/main/index.cjs');
const supervisor = desktopSupervisor(app, setProtocolClient);
app.once('browser-window-created', (_, window) => {
  window.webContents.once('did-finish-load', async () => {
    const js = value => window.webContents.executeJavaScript(value);
    const until = async expression => {
      for (let i = 0; i < 200; i++) {
        if (await js('Boolean(' + expression + ')')) return;
        await new Promise(resolve => setTimeout(resolve, 40));
      }
      throw new Error('Timed out waiting for ' + expression + '\n' + await js('document.body.innerText'));
    };
    const field = label => `document.querySelector('[aria-label="${label}"]')`;
    const click = label => js(field(label) + '.click()');
    const set = (label, value) => js(`{
      const el=${field(label)};
      Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el),'value').set.call(el,${JSON.stringify(value)});
      el.dispatchEvent(new Event(el.tagName==='SELECT'?'change':'input',{bubbles:true}));
    }`);
    try {
      await until("document.querySelector('.status-bar')?.textContent.includes('Core connected')");
      await click('Crews');
      await until("document.querySelector('[value=\"setup-test\"]')");
      await set('Saved crew', 'setup-test');
      await until(field('Edit setup-lead'));
      await click('Edit setup-lead');
      await set('Instructions', 'Check the data.');
      await set('Runtime', 'ollama');
      await set('Crew token budget', '12400');
      await set('Autonomy', 'approve-everything');
      await set('Mode', 'huddle');
      await set('Speaker selection', 'model-selected');
      await set('Maximum rounds', '4');
      await set('Who can complete the huddle', 'setup-lead');
      await set('Mode', 'delegation');
      assert.equal(await js(field('Speaker selection') + ' === null'), true);
      await set('Mode', 'huddle');
      assert.equal(await js(field('Speaker selection') + '.value'), '');
      assert.equal(await js(field('Maximum rounds') + '.value'), '');
      assert.equal(await js(field('Who can complete the huddle') + '.value'), '');
      await set('Who can complete the huddle', 'setup-analyst');
      await click('Remove setup-analyst');
      assert.equal(await js(field('Who can complete the huddle') + '.selectedOptions[0].textContent'), 'setup-analyst (removed from roster)');
      await click('Add setup-analyst as subagent');
      assert.equal(await js(field('Who can complete the huddle') + '.selectedOptions[0].textContent'), 'setup-analyst');
      await set('Maximum rounds', '2');
      await set('Speaker selection', 'rule-based');
      await click('Add setup-reviewer as subagent');
      await set('Write access', 'write');
      await set('Worktree', 'review');
      const yamlBefore = fs.readFileSync('.rolecrew/crews/setup-test.yaml', 'utf8');
      await click('Test with fake agents');
      await until("document.querySelector('[aria-label=\"Fake agent results\"]')?.innerText.includes('setup-reviewer')");
      assert.equal(fs.readFileSync('.rolecrew/crews/setup-test.yaml', 'utf8'), yamlBefore);
      assert.equal((await js("window.rolecrew.request('runs.list', {})")).runs.length, 0);
      await click('Save crew');
      await until("document.querySelector('main [role=status]')?.textContent.includes('Saved')");
      window.webContents.reload();
      await until("document.querySelector('.status-bar')?.textContent.includes('Core connected')");
      await click('Crews');
      await until("document.querySelector('[value=\"setup-test\"]')");
      await set('Saved crew', 'setup-test');
      await until(field('Edit setup-lead'));
      await click('Edit setup-lead');
      assert.equal(await js(field('Instructions') + '.value'), 'Check the data.');
      assert.equal(await js(field('Crew token budget') + '.value'), '12400');
      assert.equal(await js(field('Maximum rounds') + '.value'), '2');
      assert.equal(await js(field('Who can complete the huddle') + '.value'), 'setup-analyst');
      assert.equal(await js(field('Mode') + '.value'), 'huddle');
      assert.equal(await js(field('Speaker selection') + '.value'), 'rule-based');
      assert.equal(await js(field('Runtime') + '.value'), 'ollama');
      await click('Edit setup-reviewer');
      assert.equal(await js(field('Write access') + '.value'), 'write');
      assert.equal(await js(field('Worktree') + '.value'), 'review');
      await set('Worktree', 'new-tree');
      fs.appendFileSync('.rolecrew/crews/setup-test.yaml', '# External edit\n');
      await click('Save crew');
      await until("document.querySelector('main [role=alert]')?.textContent.includes('changed')");
      assert.match(fs.readFileSync('.rolecrew/crews/setup-test.yaml', 'utf8'), /External edit/);
      console.log('Crew setup verified');
      await supervisor.stop(); app.exit(0);
    } catch (error) { console.error(error); await supervisor.stop(); app.exit(1); }
  });
});
startShell(supervisor);
