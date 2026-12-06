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
  const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
  async function until(script) {
    const deadline = Date.now() + 8000;
    while (Date.now() < deadline) { if (await js('!!(' + script + ')')) return; await wait(30); }
    throw new Error('Timed out: ' + script + ' | ' + await js('document.body.innerText.slice(0, 400)'));
  }
  // Real key events, so the page sees what a keyboard sends.
  const key = async (keyCode, modifiers = []) => {
    win.webContents.sendInputEvent({ type: 'keyDown', keyCode, modifiers });
    if (keyCode.length === 1) win.webContents.sendInputEvent({ type: 'char', keyCode, modifiers });
    win.webContents.sendInputEvent({ type: 'keyUp', keyCode, modifiers });
    await wait(40);
  };
  const typeText = async text => { for (const c of text) await key(c); };
  const shot = async name => {
    for (const [width, height] of [[1280, 800], [1920, 1080]]) {
      win.setContentSize(width, height); await wait(150);
      writeFileSync(path.join(shots, `model-picker-${name}-${width}x${height}.png`), (await win.webContents.capturePage()).toPNG());
    }
    win.setContentSize(1280, 800);
  };
  const active = () => js("document.getElementById(document.querySelector('[role=combobox]').getAttribute('aria-activedescendant'))?.textContent");
  try {
    await win.loadURL(pathToFileURL(page).href);
    await until("document.querySelector('[role=combobox]')");
    await js("document.querySelector('[role=combobox]').focus(); document.querySelector('[role=combobox]').click()");
    await until("document.querySelector('[role=listbox]')");
    // Groups with marks, badges and prices; unset providers at the bottom.
    assert.deepEqual(await js("[...document.querySelectorAll('[role=group] > .model-picker-group')].map(g => g.lastChild.textContent)"), ['Ollama', 'OpenAI', 'OpenRouter', 'Not set up']);
    assert.equal(await js("document.querySelectorAll('[role=option]').length"), 100 + 2, 'the first 100 of 503 models render, plus the two Set up rows');
    assert.match(await js("document.querySelector('[role=status]').textContent"), /503 models, showing the first 100/);
    assert.match(await js("document.querySelectorAll('[role=option]')[0].textContent"), /llama3\.2:3b128K.*\$0 in, \$0 out/);
    assert.match(await js("document.querySelectorAll('[role=option]')[2].textContent"), /gpt-5-preview.*128K.*Tools.*Vision.*Price unknown/s);
    await shot('open');
    // Arrow keys move, Enter chooses, the closed field shows the choice with its mark.
    assert.match(await active(), /llama3\.2:3b/);
    await key('Down'); await key('Down');
    assert.match(await active(), /gpt-5-preview/);
    await key('Return');
    await until("!document.querySelector('[role=listbox]')");
    assert.deepEqual(await js('window.events'), ['chose gpt-5-preview']);
    assert.equal(await js("document.querySelector('[role=combobox]').value"), 'gpt-5-preview');
    assert.equal(await js("document.querySelector('.model-picker-field .provider-mark')?.dataset.provider"), 'openai');
    // Type to filter; Esc closes without choosing and the choice stays.
    await key('Down');
    await until("document.querySelector('[role=listbox]')");
    await typeText('model-49');
    await until("document.querySelector('[role=status]').textContent === '11 models.'");
    await key('Escape');
    await until("!document.querySelector('[role=listbox]')");
    assert.equal(await js("document.querySelector('[role=combobox]').value"), 'gpt-5-preview');
    assert.equal((await js('window.events')).length, 1);
    // Filtering 500 models stays quick.
    await key('Down');
    const started = Date.now();
    await typeText('model-4');
    await until("document.querySelector('[role=status]').textContent.startsWith('111 models')");
    assert.ok(Date.now() - started < 2500, 'typing into a 500 model list stays responsive');
    // A Set up row reports the provider and closes.
    await js("document.querySelector('[role=combobox]').select()"); await key('Delete'); await typeText('kimi');
    await until("[...document.querySelectorAll('[role=option]')].some(o => o.textContent.includes('Kimi'))");
    await shot('filtered');
    await key('Return');
    assert.deepEqual((await js('window.events')).at(-1), 'setup kimi');
    // No match.
    await key('Down'); await until("document.querySelector('[role=listbox]')");
    await typeText('zzzz');
    await until("document.querySelector('[role=status]')?.textContent === 'No models match.'");
    console.log('Model picker verified');
    app.exit(0);
  } catch (error) { console.error(error); app.exit(1); }
});
