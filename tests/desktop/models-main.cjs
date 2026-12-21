const { app, BrowserWindow } = require('electron');
const assert = require('node:assert/strict');
const { mkdirSync, writeFileSync } = require('node:fs');
const path = require('node:path');
const { pathToFileURL } = require('node:url');

app.whenReady().then(async () => {
  const shots = process.argv.at(-1), page = process.argv.at(-2);
  mkdirSync(shots, { recursive: true });
  const win = new BrowserWindow({ show:false, width:1280, height:800, useContentSize:true, webPreferences:{backgroundThrottling:false} });
  const js = script => win.webContents.executeJavaScript(script).catch(error => { throw new Error(error.message + ' <- ' + script.slice(0, 120)); });
  async function until(script) {
    const deadline = Date.now() + 8000;
    while (Date.now() < deadline) { if (await js('!!(' + script + ')')) return; await new Promise(resolve => setTimeout(resolve, 30)); }
    throw new Error('Timed out: ' + script + ' | ' + await js('document.body.innerText.slice(0, 600)'));
  }
  const click = label => js(`[...document.querySelectorAll('button, input[role=switch]')].find(b => b.textContent.trim() === ${JSON.stringify(label)} || b.getAttribute('aria-label') === ${JSON.stringify(label)}).click()`);
  const type = (selector, value) => js(`(() => { const el = document.querySelector(${JSON.stringify(selector)});
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(el, ${JSON.stringify(value)}); el.dispatchEvent(new Event('input', { bubbles: true })); })()`);
  async function shot(name) {
    for (const [width, height] of [[1280, 800], [1920, 1080]]) {
      win.setContentSize(width, height);
      await new Promise(resolve => setTimeout(resolve, 150));
      writeFileSync(path.join(shots, `models-${name}-${width}x${height}.png`), (await win.webContents.capturePage()).toPNG());
    }
    win.setContentSize(1280, 800);
  }
  const log = method => js(`window.fixture.log.filter(e => e.method === ${JSON.stringify(method)})`);
  const secret = 'sk-proj-' + 'K'.repeat(32);
  try {
    // Loading: the provider list is held until released.
    await win.loadURL(pathToFileURL(page).href + '?hold');
    await until("document.body.innerText.includes('Loading providers')");
    assert.equal(await js("document.querySelectorAll('.provider-status').length"), 0, 'loading does not claim providers are missing');
    await shot('loading');
    await js('window.release()');
    // Unreachable Ollama, every cloud provider not set up.
    await until("document.querySelector('[data-provider-row=ollama] .provider-status')?.textContent.includes('Unreachable')");
    assert.equal(await js(`[...document.querySelectorAll('[data-provider-row]')].filter(r => r.textContent.includes('Not set up')).length`), 6);
    await shot('unreachable');

    // Set up OpenAI beside the list, not in a dialog: it says calls leave the computer and the key field is a password field.
    const row = id => js(`document.querySelector('[data-provider-row=${id}]').click()`);
    const detail = "document.querySelector('.provider-detail')";
    const line = text => until(`document.querySelector('.provider-detail .test-line')?.textContent.includes(${JSON.stringify(text)})`);
    await row('openai');
    await until(`${detail}?.querySelector('h2').textContent === 'OpenAI'`);
    assert.equal(await js("!!document.querySelector('dialog')"), false);
    assert.match(await js(detail + '.innerText'), /Calls to OpenAI leave this computer and are billed to your key\./);
    assert.equal(await js("document.querySelector('.provider-detail input[type=password]').autocomplete"), 'off');
    await type('.provider-detail input[type=password]', secret);
    await click('Save and test');
    await line('rejected the key');
    assert.equal(await js("document.querySelector('.provider-detail .test-line').classList.contains('error')"), true);
    assert.equal((await log('connections.add')).length, 1);
    const sent = await log('connections.setKey');
    assert.equal(sent.length, 1);
    assert.equal(sent[0].params.key, secret);
    // After submit the key is gone from the field and the page, and no later response carried it.
    assert.equal(await js("document.querySelector('.provider-detail input[type=password]')?.value ?? ''"), '');
    assert.equal(await js(`document.documentElement.outerHTML.includes(${JSON.stringify(secret)})`), false);
    assert.match(await js(detail + '.innerText'), /Saved in Windows Credential Manager, changed 5 Dec 2026/);
    await shot('key-rejected');

    // Replace the key; this time the provider accepts it. The line says it is testing, then what it found.
    await js('window.fixture.acceptKey = true; window.fixture.testHold = new Promise(resolve => { window.releaseTest = resolve; }); true');
    await click('Replace key');
    await type('.provider-detail input[type=password]', secret + '2');
    await click('Save key');
    await line('Testing…');
    await js('window.fixture.testHold = null; window.releaseTest()');
    await until(`/Connected in \\d+ ms\\. 2 models\\./.test(document.querySelector('.provider-detail .test-line').textContent)`);
    assert.equal((await log('connections.setKey')).length, 2);
    assert.equal(await js(`document.documentElement.outerHTML.includes(${JSON.stringify(secret)})`), false);
    await until("document.querySelector('[data-provider-row=openai]').textContent.includes('Connected')");
    // A provider saved earlier and not tested since the app opened.
    await js("window.fixture.connections.push({connectionId:'kimi',provider:'kimi',endpoint:'https://api.moonshot.ai/v1',credentialStored:true,credentialChangedAt:null}); true");
    await click('Test connection');
    await line('Connected');
    await row('kimi');
    await until("document.querySelector('.provider-detail[aria-label=Kimi]')");
    assert.equal(await js("document.querySelectorAll('.provider-detail').length"), 1, 'switching removes the previous provider form');
    await line('Not tested in this session');
    await row('openai');

    // Models table: a known price with its source, an unknown price that can be set, enable and filters.
    await until("document.querySelector('.models-table table')");
    const table = await js("document.querySelector('.models-table').innerText");
    assert.match(table, /Bundled table, as of 2026-11-01/);
    assert.match(table, /Price unknown/);
    await shot('models-table');
    await click('Set price');
    await type('.price-form input[aria-label^=Input]', '1.5');
    await type('.price-form input[aria-label^=Output]', '6');
    await click('Save price');
    await until("document.querySelector('.models-table').innerText.includes('Set by you')");
    assert.deepEqual((await log('prices.set'))[0].params, { connectionId: 'openai', modelId: 'gpt-5-preview', inputPerMillion: '1.5', outputPerMillion: '6' });
    await click('Enable gpt-4o-mini');
    await until("!document.querySelector('[aria-label=\"Enable gpt-4o-mini\"]').checked");
    assert.equal((await log('models.setEnabled')).at(-1).params.enabled, false);
    await click('Vision');
    await until("document.querySelectorAll('.models-table tbody tr').length === 1");
    await click('Vision');
    await type('.models-table input[type=search]', 'zzz');
    await until("document.querySelector('.models-table [role=status]')?.textContent.includes('No models match')");
    await shot('models-empty-filter');

    // Remove asks once and names the crews that use the provider.
    await click('Remove');
    await until(`${detail}.innerText.includes('Crews that use it: returns-review.')`);
    await click('Confirm remove');
    await until("document.querySelector('[data-provider-row=openai]').textContent.includes('Not set up')");
    assert.equal((await log('connections.remove')).length, 1);
    // UI-46: a tab shows the core's kept result at once, says how old it is, and updates in place when the live check lands.
    const hold = () => js('window.fixture.holdLive = new Promise(resolve => { window.releaseLive = resolve; }); true');
    const release = () => js('window.fixture.holdLive = null; window.releaseLive(); true');
    const minutesAgo = n => `new Date(Date.now() - ${n} * 60000).toISOString()`;
    await hold();
    await js(`window.fixture.lastOllama = { running: true, version: '0.5.6', endpoint: 'http://localhost:11434', message: 'Ollama is running.', checkedAt: ${minutesAgo(5)},
      models: [window.installed('cached:1b')] }; true`);
    await click('Local models');
    await until("document.querySelector('[data-installed=\"cached:1b\"]')");
    assert.match(await js("document.querySelector('.local-models').innerText"), /Ollama is running/);
    await until("document.querySelector('.local-models .check-age')?.textContent === 'Checked 5 minutes ago · Refreshing…'");
    await shot('ollama-cached');
    await release();
    await until("document.querySelector('.ollama-status.stopped') && !document.querySelector('[data-installed=\"cached:1b\"]')");
    await until("document.querySelector('.local-models .check-age')?.textContent === 'Checked just now'");
    // Local models: Ollama stopped, then running with installed models; a recorded pull stream, cancel, failure and remove.
    await click('Local models');
    await until("document.querySelector('.ollama-status.stopped')");
    assert.match(await js("document.querySelector('.ollama-status').innerText"), /Start Ollama, then retry\./);
    assert.equal(await js("document.querySelector('.download-form button').disabled"), true);
    await shot('ollama-not-running');
    await js(`window.fixture.ollama = { running: true, version: '0.5.7', endpoint: 'http://localhost:11434', message: 'Ollama is running.',
      models: [window.installed('llama3.2:1b', { sizeBytes: 1321098329, parameterSize: '1.2B' }), window.installed('qwen2.5-coder:1.5b', { family: 'qwen2', parameterSize: '1.5B', sizeBytes: 986061892 })] }`);
    await click('Retry');
    await until("document.querySelectorAll('[data-installed]').length === 2");
    assert.match(await js("document.querySelector('[data-installed=\"llama3.2:1b\"]').innerText"), /1\.3 GB.*Q4_K_M.*1 Dec 2026/s);
    await shot('ollama-installed');
    // A pull from the recommended list streams progress; the bar follows the recorded layer progress.
    await click('Download llama3.2:3b');
    await until("document.querySelector('.download[data-model=\"llama3.2:3b\"] progress')");
    await js(`window.emit(['model.pull_progress', { modelId: 'llama3.2:3b', status: 'pulling manifest', completed: null, total: null }],
      ['model.pull_progress', { modelId: 'llama3.2:3b', status: 'pulling dde5aa3fc5ff', completed: 804000000, total: 2019393189 }])`);
    await until("document.querySelector('.download progress')?.value === 39");
    assert.match(await js("document.querySelector('.download').innerText"), /pulling dde5aa3fc5ff · 39%/);
    assert.equal(await js("document.querySelector('[aria-label=\"Download llama3.2:3b\"]').disabled"), true);
    await shot('ollama-downloading');
    await click('Cancel');
    await until("document.querySelector('.download')?.innerText.includes('Download cancelled.')");
    assert.equal((await log('ollama.cancelPull')).length, 1);
    // A disk-full failure names the fix and offers a retry.
    await click('Download llama3.2:3b');
    await js(`window.emit(['model.pull_failed', { modelId: 'llama3.2:3b', code: 'pull.disk_full', message: 'There is not enough disk space for llama3.2:3b. Free up space or remove a model you no longer use, then try again.' }])`);
    await until("document.querySelector('.download [class=error]')");
    assert.equal(await js("document.querySelector('.download').getAttribute('role')"), 'alert');
    await shot('ollama-download-failed');
    // Completion: the model appears in the installed list and in the catalog reload.
    await js(`window.fixture.pulling.resolve({}); window.fixture.ollama.models.push(window.installed('llama3.2:3b'));
      window.emit(['model.pull_completed', { modelId: 'llama3.2:3b' }])`);
    await until("document.querySelector('[data-installed=\"llama3.2:3b\"]')");
    await until("document.querySelector('[aria-label=\"Download llama3.2:3b\"]').textContent === 'Installed'");
    assert.ok((await log('models.list')).length >= 3, 'the model list reloads when a download finishes');
    // Remove with confirmation.
    await click('Remove qwen2.5-coder:1.5b');
    await click('Confirm remove');
    await until("!document.querySelector('[data-installed=\"qwen2.5-coder:1.5b\"]')");
    assert.equal((await log('ollama.remove'))[0].params.model, 'qwen2.5-coder:1.5b');
    // A bad name is refused before anything is sent.
    await type('.download-form input', 'bad name');
    await click('Download');
    await until("document.querySelector('.local-models [role=alert]')?.textContent.includes('Use a model name')");
    assert.equal((await log('ollama.pull')).length, 2);
    // CLI agents: one ready, one missing, one signed out; Recheck picks up a change without a restart.
    await hold();
    await js(`window.fixture.lastChecks = { checks: window.fixture.checks.map(c => c.name === 'Codex' ? { ...c, available: true, detail: '0.40.0', status: 'found' } : c),
      checkedAt: ${minutesAgo(12)} }; true`);
    await click('CLI agents');
    await until("document.querySelector('[data-cli=codex]')?.dataset.state === 'ready'");
    await until("document.querySelector('.cli-agents .check-age')?.textContent === 'Checked 12 minutes ago · Refreshing…'");
    await release();
    await until("document.querySelector('[data-cli=codex]').dataset.state === 'missing'");
    await until("document.querySelector('.cli-agents .check-age')?.textContent === 'Checked just now'");
    await js('window.fixture.lastChecks = null; true');
    await until("document.querySelectorAll('[data-cli]').length === 3");
    assert.deepEqual(await js("[...document.querySelectorAll('[data-cli]')].map(r => r.dataset.cli + ':' + r.dataset.state)"),
      ['claude-code:ready', 'codex:missing', 'gemini-cli:needs-sign-in']);
    assert.match(await js('document.body.innerText'), /never sees its sign-in or keys/);
    assert.equal(await js("document.querySelector('[data-cli=codex] a').getAttribute('href')"), 'https://developers.openai.com/codex/cli');
    await shot('cli-agents');
    await click('Copy sign-in command for Gemini CLI');
    await until("window.fixture.copied === 'gemini'");
    await js("window.fixture.checks = window.fixture.checks.map(c => c.name === 'Codex' ? { ...c, available: true, detail: '0.50.0', status: 'found' } : c)");
    await click('Recheck');
    await until("document.querySelector('[data-cli=codex]').dataset.state === 'ready'");
    assert.equal((await log('system.checks')).length, 2);
    console.log('Models screen verified');
    app.exit(0);
  } catch (error) { console.error(error); app.exit(1); }
});
