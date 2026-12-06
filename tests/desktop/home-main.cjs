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
    const deadline = Date.now() + 8000;
    while (Date.now() < deadline) { if (await js('!!(' + script + ')')) return; await new Promise(resolve => setTimeout(resolve, 30)); }
    throw new Error('Timed out: ' + script + ' | ' + await js('document.body.innerText.slice(0, 600)'));
  }
  const click = label => js(`[...document.querySelectorAll('button')].find(b => b.textContent.trim().startsWith(${JSON.stringify(label)})).click()`);
  async function shot(name) {
    for (const [width, height] of [[1280, 800], [1920, 1080]]) {
      win.setContentSize(width, height);
      await new Promise(resolve => setTimeout(resolve, 150));
      writeFileSync(path.join(shots, `${name}-${width}x${height}.png`), (await win.webContents.capturePage()).toPNG());
    }
    win.setContentSize(1280, 800);
  }
  const stored = () => js(`JSON.parse(localStorage.getItem('rolecrew.workbench.layout.v1') || 'null')?.layout`);
  try {
    // Skip keeps Workbench and stores it, so the chooser never returns.
    await win.loadURL(pathToFileURL(page).href);
    await until("document.querySelector('.chooser h1')?.textContent === 'How do you want to work?'");
    assert.equal(await js("document.querySelectorAll('.chooser-options button').length"), 2);
    await shot('chooser');
    await click('Skip');
    await until("document.querySelector('.home')");
    assert.equal(await stored(), 'workbench');
    await win.loadURL(pathToFileURL(page).href);
    await until("document.querySelector('.home')");
    assert.equal(await js("!!document.querySelector('.chooser')"), false);

    // Native stores the choice and starts in the light theme.
    await js("localStorage.clear()");
    await win.loadURL(pathToFileURL(page).href);
    await until("document.querySelector('.chooser')");
    await click('Native');
    await until("document.querySelector('.home')");
    assert.equal(await stored(), 'native');
    assert.equal(await js("JSON.parse(localStorage.getItem('rolecrew.workbench.layout.v1')).theme"), 'light');

    // Home: setup summary, recent runs newest first, crew templates, and the actions.
    await until("document.querySelector('.home-checks')");
    assert.match(await js("document.querySelector('[aria-labelledby=home-setup]').innerText"), /1 of 2 setup item needs attention\.[\s\S]*Git[\s\S]*Ready[\s\S]*Codex[\s\S]*Not installed/);
    assert.deepEqual(await js("[...document.querySelectorAll('.home-runs button')].map(b => b.textContent)"), ['Newest run', 'Older run']);
    assert.deepEqual(await js("[...document.querySelectorAll('.home-crews strong')].map(b => b.textContent)"), ['Bug fix', 'Analyst debate']);
    await shot('home');
    await click('Newest run'); await click('Analyst debate'); await click('New run'); await click('Open Models');
    assert.deepEqual(await js('window.log'), ['open b', 'new analyst-debate', 'new ', 'models']);
    console.log('Home verified'); app.exit(0);
  } catch (error) { console.error(error); app.exit(1); }
});
