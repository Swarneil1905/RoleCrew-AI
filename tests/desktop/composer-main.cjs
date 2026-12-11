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
  const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
  async function until(script) {
    const deadline = Date.now() + 8000;
    while (Date.now() < deadline) { if (await js('!!(' + script + ')')) return; await wait(30); }
    throw new Error('Timed out: ' + script + ' | ' + await js('document.body.innerText.slice(0, 600)'));
  }
  const log = () => js('window.log');
  const key = async (keyCode, modifiers = []) => {
    win.webContents.sendInputEvent({ type:'keyDown', keyCode, modifiers }); win.webContents.sendInputEvent({ type:'keyUp', keyCode, modifiers }); await wait(80);
  };
  const type = text => js(`{ const el = document.querySelector('#live textarea');
    Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(el, ${JSON.stringify(text)});
    el.dispatchEvent(new Event('input', { bubbles:true })); el.focus(); }`);
  async function shot(name) {
    for (const [width, height] of [[1280, 800], [1920, 1080]]) {
      win.setContentSize(width, height); await wait(150);
      writeFileSync(path.join(shots, `${name}-${width}x${height}.png`), (await win.webContents.capturePage()).toPNG());
    }
    win.setContentSize(1280, 800);
  }
  try {
    await win.loadURL(pathToFileURL(page).href);
    await until("document.querySelector('#live textarea')");
    assert.deepEqual(await js("[...document.querySelectorAll('#live select option')].map(o => o.textContent)"), ['Everyone', 'Lead · Analyst', 'Reviewer']);
    // UI-44: the main agent is addressed by default; Everyone and each subagent are options.
    assert.equal(await js("document.querySelector('#live select').value"), 'analyst');
    assert.equal(await js("document.querySelector('#live .composer-hint').textContent"), 'Lead reads this before its next step.');
    const pick = value => js(`{ const s = document.querySelector('#live select');
      Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value').set.call(s, '${value}'); s.dispatchEvent(new Event('change', { bubbles:true })); }`);
    await pick('all');
    assert.equal(await js("document.querySelector('#live .composer-hint').textContent"), 'Everyone reads this before their next step.');
    await pick('analyst');
    assert.equal(await js("document.querySelector('#live button.primary').disabled"), true, 'Send waits for text');

    await type('Skip the appendix.');
    await key('Return', ['shift']);
    assert.equal((await log()).length, 0, 'Shift+Enter does not send');
    await shot('composer');
    await key('Return');
    await until('window.log.length === 1');
    assert.deepEqual((await log())[0], { method:'runs.postMessage', params:{ runId:'r1', to:['analyst'], text:'Skip the appendix.' } });
    await until("document.querySelector('#live textarea').value === ''");
    assert.match(await js("document.querySelector('#live .composer-hint').textContent"), /^Sent\./);

    // UI-44: a finished run has no composer, only Run again with the same goal.
    assert.equal(await js("!!document.querySelector('#done textarea, #done select')"), false);
    await js("[...document.querySelectorAll('#done button')].find(b => b.textContent === 'Run again with this goal').click()");
    assert.equal(await js('window.seed.goal'), 'Summarize returns');

    await js(`{ const el = document.querySelector('#ending textarea');
      Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(el, 'Check the totals'); el.dispatchEvent(new Event('input', { bubbles:true })); }`);
    await js('window.endRun()');
    await until("document.querySelector('#ending .composer-hint')?.textContent === 'The run ended before this was sent: Check the totals'");

    assert.match(await js("document.querySelector('#stuck').textContent"), /Analyst may have been changing files/);
    await js("[...document.querySelectorAll('#stuck button')].find(b => b.textContent === 'Review changes').click()");
    assert.deepEqual(await js('window.opened'), ['diff']);
    await shot('reconcile');
    for (const [label, action] of [['Resume', 'resume'], ['Discard changes', 'discard_changes'], ['Stop', 'stop']]) {
      await js(`[...document.querySelectorAll('#stuck button')].find(b => b.textContent === ${JSON.stringify(label)}).click()`);
      await until(`window.log.some(entry => entry.params.action === '${action}')`);
    }
    assert.deepEqual((await log()).slice(1).map(entry => [entry.method, entry.params.runId]), [['runs.reconcile','r2'],['runs.reconcile','r2'],['runs.reconcile','r2']]);
    console.log('Composer verified');
    app.exit(0);
  } catch (error) { console.error(error); app.exit(1); }
});
