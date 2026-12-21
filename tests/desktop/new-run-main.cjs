const { app, BrowserWindow } = require('electron');
const assert = require('node:assert/strict');
const { mkdirSync, writeFileSync } = require('node:fs');
const path = require('node:path');
const { pathToFileURL } = require('node:url');

app.whenReady().then(async () => {
  const shots = process.argv.at(-1), page = process.argv.at(-2);
  mkdirSync(shots, { recursive: true });
  const win = new BrowserWindow({ show:false, width:1280, height:800, useContentSize:true, webPreferences:{backgroundThrottling:false} });
  const js = script => win.webContents.executeJavaScript(script);
  async function until(script) {
    const deadline = Date.now() + 20000;
    while (Date.now() < deadline) { if (await js('!!(' + script + ')')) return; await new Promise(resolve => setTimeout(resolve, 30)); }
    throw new Error('Timed out: ' + script + ' | ' + await js('document.body.innerText.slice(0, 800)'));
  }
  const click = label => js(`[...document.querySelectorAll('button')].find(b => b.textContent.trim().startsWith(${JSON.stringify(label)})).click()`);
  const type = text => js(`(() => { const t = document.querySelector('textarea'); Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(t, ${JSON.stringify(text)}); t.dispatchEvent(new Event('input', {bubbles:true})); })()`);
  async function shot(name) {
    for (const [width, height] of [[1280, 800], [1920, 1080]]) {
      win.setContentSize(width, height);
      await new Promise(resolve => setTimeout(resolve, 150));
      writeFileSync(path.join(shots, `${name}-${width}x${height}.png`), (await win.webContents.capturePage()).toPNG());
    }
    win.setContentSize(1280, 800);
  }
  const text = selector => js(`document.querySelector(${JSON.stringify(selector)}).innerText`);
  try {
    await win.loadURL(pathToFileURL(page).href);
    await until("document.querySelectorAll('.nr-card[role=radio]').length === 4");
    await js('window.finishProbe()');
    await until("document.querySelector('section[aria-labelledby=nr-agents] input')?.value === 'qwen3'");
    // Empty: goal first, Single agent selected, nothing to preview yet.
    assert.equal(await js("document.querySelector('.new-run h1').textContent"), 'New run');
    assert.equal(await js("document.querySelector('.nr-title').textContent"), 'Goal');
    assert.deepEqual(await js("[...document.querySelectorAll('.nr-cards strong')].map(s => s.textContent)"), ['Single agent', 'mixed', 'unready', 'codexed']);
    // UI-57: each card names its mode after the provider marks, as the target does.
    assert.deepEqual(await js("[...document.querySelectorAll('.nr-card .nr-meta small')].map(s => s.textContent)"), ['Direct', 'Delegation', 'Huddle', 'Delegation']);
    assert.equal(await js("document.querySelector('.nr-footer .primary').disabled"), true);
    await shot('empty');

    // A mixed crew: members, their models, and where data goes.
    await click('mixed');
    await until("document.querySelectorAll('.nr-agents li').length === 2");
    assert.match(await text('.nr-agents'), /lead[\s\S]*Main agent · writes[\s\S]*researcher[\s\S]*Subagent · read only/);
    // UI-57: each row prices itself, and the field names the provider.
    assert.deepEqual(await js("[...document.querySelectorAll('.nr-agent-cost')].map(e => e.textContent)").then(c => c.map(x => /^\$[\d.]+ to \$[\d.]+$/.test(x) || x)),
      [true, 'Free, local']);
    assert.deepEqual(await js("[...document.querySelectorAll('.nr-agents .model-picker-provider')].map(e => e.textContent)"), ['Anthropic', 'Local']);
    await click('Edit crew');
    assert.equal(await js('window.log.at(-1)'), 'crew mixed');
    await js('window.log.length = 0');
    assert.deepEqual(await js("[...document.querySelectorAll('.nr-agents input')].map(i => i.value)"), ['Claude Opus', 'qwen3']);
    assert.match(await text('.nr-footer'), /About \$[\d.]+–\$[\d.]+\. Sent to Anthropic\. Billed to your key\./);
    // A Codex member sends data to OpenAI even on a local model, so the footer and the approval name it.
    await click('codexed');
    await until("document.querySelector('.nr-footer p').textContent.includes('OpenAI')");
    assert.match(await text('.nr-footer p'), /^Billed by the CLI account\. Sent to OpenAI\.$/);
    assert.match(await text('.nr-consent'), /Send this run’s data to OpenAI/);
    await click('mixed');
    await until("document.querySelectorAll('.nr-agents li').length === 2");
    // No typed model or path field exists.
    assert.equal(await js("document.querySelectorAll('input[type=text], input:not([type])').length - document.querySelectorAll('.model-picker input').length"), 0);
    await type('Fix the returns total');
    await click('Choose folder');
    await until("document.querySelector('.nr-workspaces [aria-checked=true]')");
    // QA-09: the card names the folder, its parent shortened, and the branch the check found.
    await until("document.querySelector('.nr-workspaces [aria-checked=true] .nr-branch').textContent === 'main'");
    assert.match(await text('.nr-workspaces [aria-checked=true]'), /^ledger\s+C:\\Work\s+main$/);
    assert.equal(await js("document.querySelector('.nr-workspaces [aria-checked=true]').title"), 'C:\\Work\\ledger');
    await shot('mixed-crew');
    assert.match(await text('.nr-consent'), /Send this run’s data to Anthropic/);
    assert.equal(await js("document.querySelector('.nr-footer .primary').disabled"), true);
    await js("document.querySelector('.nr-consent input').click()");
    await until("!document.querySelector('.nr-footer .primary').disabled");
    await click('Start run');
    await until("window.log.length === 2");
    assert.deepEqual(await js('window.log'), [{ modelApproval:'cloudOnly', crewId:'anthropic:claude-opus', crewFile:'mixed', workspaceId:'C:\\Work\\ledger', goal:'Fix the returns total', connectionId:'anthropic', model:'claude-opus',
      overrides: [{agentId:'lead',connectionId:'anthropic',model:'claude-opus'}, {agentId:'researcher',connectionId:'ollama',model:'qwen3'}] }, 'created r1']);
    assert.deepEqual(await js("JSON.parse(localStorage.getItem('rolecrew.workspaces.recent.v1'))"), ['C:\\Work\\ledger']);

    // QA-01: a refused start shows the core's own sentence, and editing the form clears it.
    await js('window.failNext = true; window.log.length = 0');
    await js("document.querySelector('.nr-consent input').click()");
    await until("!document.querySelector('.nr-footer .primary').disabled");
    await click('Start run');
    await until("document.querySelector('.nr-footer .error')");
    assert.equal(await text('.nr-footer .error'), 'Choose a folder that is a git repository.');
    await type('Fix the returns total today');
    await until("!document.querySelector('.nr-footer .error')");

    // A provider that is not set up blocks the preview and says what to do.
    await click('unready');
    await until("document.querySelector('.nr-agents .error')");
    assert.match(await text('.nr-agents .error'), /lead uses a provider that is not set up\.\s*Set it up/);
    assert.equal(await js("document.querySelector('.nr-footer .primary').disabled"), true);
    await shot('provider-not-set-up');
    await click('Set it up');
    assert.equal((await js('window.log')).at(-1), 'models');

    // QA-09: a folder that wraps a repository is caught on pick, keeps the other folders listed, and offers the one inside.
    await click('mixed');
    await js("void (window.rolecrewFolders.choose = async () => 'C:\\\\Downloads\\\\Birthday')");
    await click('Choose folder');
    await until("document.querySelector('.nr-folder-note')");
    assert.match(await text('.nr-folder-note'), /Not a git repository, but “site” inside it is one\.\s*Use site/);
    assert.equal(await js("document.querySelector('.nr-folder .nr-branch-nested').textContent"), 'Plain folder');
    await click('Use site');
    await until("document.querySelector('.nr-workspaces [aria-checked=true]')?.title === 'C:\\\\Downloads\\\\Birthday\\\\site'");
    assert.deepEqual(await js("[...document.querySelectorAll('.nr-folder strong')].map(s => s.textContent)"), ['site', 'Birthday', 'ledger']);
    assert.equal(await js("getComputedStyle(document.querySelector('.nr-footer')).position"), 'sticky');

    // QA-14: a check that times out says so and can be run again; it never reads Not found.
    await js("void (window.rolecrewFolders.choose = async () => 'C:\\\\Work\\\\Slow')");
    await click('Choose folder');
    await until("document.querySelector('.nr-folder-note')?.textContent.includes('in time')");
    assert.match(await text('.nr-folder-note'), /Couldn’t check this folder in time\.\s*Check again/);
    assert.equal(await js("document.querySelector('.nr-workspaces [aria-checked=true] .nr-branch').textContent"), 'Couldn’t check');
    await click('Check again');
    await until("document.querySelector('.nr-workspaces [aria-checked=true] .nr-branch').textContent === 'main'");
    // Returning from Crews must never start a single-agent run for a missing saved crew.
    await js("window.openDraft({crew:'missing-crew',goal:'Check this goal'})");
    await until("document.querySelector('.new-run [role=alert]')?.textContent.includes('missing-crew')");
    assert.equal(await js("document.querySelector('.nr-footer .primary').disabled"), true);
    console.log('New run verified'); app.exit(0);
  } catch (error) { console.error(error); app.exit(1); }
});
