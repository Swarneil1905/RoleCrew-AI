const assert = require('node:assert/strict');
const { app } = require('electron');
const { EventEmitter } = require('node:events');
const { mkdirSync, writeFileSync } = require('node:fs');
const path = require('node:path');
const timeout = setTimeout(() => app.exit(1), 25000);
const requests = [];
const runs = [];
const transport = new EventEmitter();
transport.request = async (method, params) => {
  requests.push({ method, params });
  if (method === 'runs.list') return { runs };
  if (method === 'runs.start') {
    const run = { runId: 'test-run', crewId: params.crewId, goal: params.goal, state: 'awaiting_approval', lastSeq: 2 };
    runs.push(run); return run;
  }
  if (method === 'preview.get') return { previewId: 'preview-1', provider: 'ollama', model: 'test-model', endpoint: 'http://localhost:11434', packet: 'owner-entered test prompt', consentScope: 'exact-test-consent', estTokensIn: 6, estTokensOut: 10, estUsd: null };
  if (method === 'approvals.decide') { runs[0].state = 'running'; return {}; }
  if (method === 'runs.pause') { runs[0].state = 'paused'; return runs[0]; }
  if (method === 'runs.resume') { runs[0].state = 'running'; return runs[0]; }
  if (method === 'runs.stop') { runs[0].state = 'cancelled'; return runs[0]; }
  if (method === 'system.ping') return {};
  throw new Error(`Unexpected test request: ${method}`);
};
const { startShell, setProtocolClient } = require('../../src/app/main/index.cjs');
setProtocolClient(transport);
app.once('browser-window-created', (_event, window) => {
  window.show();
  const contents = window.webContents;
  contents.once('did-finish-load', async () => {
    const js = expression => contents.executeJavaScript(expression);
    const until = expression => js(`new Promise((resolve,reject)=>{const start=Date.now();function check(){if(${expression})resolve(true);else if(Date.now()-start>5000)reject(new Error('Timed out: '+${JSON.stringify(expression)}));else setTimeout(check,20)}check()})`);
    const click = text => js(`[...document.querySelectorAll('button')].find(b=>b.textContent.trim()===${JSON.stringify(text)}).click()`);
    const key = (key, ctrlKey = false) => js(`document.activeElement.dispatchEvent(new KeyboardEvent('keydown',{key:${JSON.stringify(key)},ctrlKey:${ctrlKey},bubbles:true,cancelable:true}))`);
    try {
      await until(`document.querySelector('.sidebar-note')?.textContent.includes('No runs yet')`);
      assert.equal(await js(`document.querySelectorAll('[data-focus-region]').length`), 6);
      const screenshotDir = path.resolve(__dirname, '../../artifacts/workbench');
      mkdirSync(screenshotDir, { recursive: true });
      writeFileSync(path.join(screenshotDir, 'dark-1280.png'), (await contents.capturePage()).toPNG());
      await key('b', true);
      assert.equal(await js(`!!document.querySelector('.sidebar')`), false);
      await key('b', true);
      await js(`document.querySelector('[aria-label="Resize sidebar"]').focus()`);
      await key('ArrowRight');
      await until(`document.querySelector('[aria-label="Resize sidebar"]').getAttribute('aria-valuenow')==='276'`);
      assert.equal(await js(`JSON.parse(localStorage.getItem('rolecrew.workbench.layout.v1')).sidebarWidth`), 276);
      contents.reload();
      await until(`document.querySelector('[aria-label="Resize sidebar"]')?.getAttribute('aria-valuenow')==='276'`);
      await js(`document.querySelector('[aria-label="Resize bottom panel"]').focus()`);
      await key('End');
      assert.equal(await js(`Number(document.querySelector('[aria-label="Resize bottom panel"]').getAttribute('aria-valuenow'))`), await js('Math.round(innerHeight/2)'));
      await key('j', true);
      assert.equal(await js(`!!document.querySelector('.bottom-panel')`), false);
      await key('j', true);
      await js(`document.querySelector('.activity-bar button').focus()`);
      await key('F6');
      assert.equal(await js(`document.activeElement.closest('[data-focus-region]').getAttribute('aria-label')`), 'Runs sidebar');
      await js(`for (const [selector,value] of [['.field-grid input','test-model'],['.field-grid label:nth-child(2) input','test workspace'],['textarea','owner-entered test prompt']]) { const element=document.querySelector(selector);const setter=Object.getOwnPropertyDescriptor(element.tagName==='TEXTAREA'?HTMLTextAreaElement.prototype:HTMLInputElement.prototype,'value').set;setter.call(element,value);element.dispatchEvent(new Event('input',{bubbles:true})); }`);
      await js(`document.querySelector('textarea').focus()`);
      await key('b', true);
      assert.equal(await js(`!!document.querySelector('.sidebar')`), true, 'Typing must not trigger Workbench shortcuts');
      await click('Preview run →');
      await until(`!!document.querySelector('.dispatch-preview pre')`);
      assert.equal(await js(`document.querySelector('.dispatch-preview pre').textContent`), 'owner-entered test prompt');
      assert.match(await js(`document.querySelector('.dispatch-preview').textContent`), /Price unknown/);
      await click('Approve and start');
      await until(`!document.querySelector('.dispatch-preview')`);
      assert.deepEqual(requests.find(request => request.method === 'approvals.decide').params, { approvalId: 'preview-1', decision: 'approve', note: 'exact-test-consent' });
      await click('Pause'); await until(`document.querySelector('.run-heading').textContent.includes('Paused')`);
      await click('Resume'); await until(`document.querySelector('.run-heading').textContent.includes('Running')`);
      await click('Stop run'); await click('Keep running');
      assert.equal(requests.some(request => request.method === 'runs.stop'), false);
      await click('Stop run'); await click('Confirm stop'); await until(`document.querySelector('.run-heading').textContent.includes('Stopped')`);
      await js(`document.querySelector('.editor-tabs [aria-selected=true]').focus()`);
      await key('w', true);
      await until(`document.querySelector('main h1')?.textContent==='RoleCrew AI'`);
      await js(`document.querySelector('[aria-label="Settings"]').click()`);
      await js(`const select=document.querySelector('select');select.value='light';select.dispatchEvent(new Event('change',{bubbles:true}))`);
      await until(`document.documentElement.dataset.theme==='light'`);
      window.setSize(1920, 1080);
      await until(`innerWidth>1600`);
      writeFileSync(path.join(screenshotDir, 'light-1920.png'), (await contents.capturePage()).toPNG());
      window.setSize(1024, 640);
      await until(`innerWidth<1100`);
      assert.equal(await js(`document.documentElement.scrollWidth > innerWidth`), false, 'Compact window must not overflow');
      contents.setZoomFactor(2);
      await until(`innerWidth<600`);
      assert.equal(await js(`document.documentElement.scrollWidth > innerWidth`), false, '200% zoom must not overflow');
      contents.setZoomFactor(1);
      await until(`innerWidth>900`);
      await click('Reset layout');
      await until(`document.querySelector('[aria-label="Resize sidebar"]').getAttribute('aria-valuenow')==='260'`);
      await js(`document.querySelector('[aria-label="Connections"]').click()`);
      await click('Test core connection');
      await until(`document.querySelector('.connection-row[role=status]')?.textContent.includes('Core connected')`);
      assert.equal(await js(`document.documentElement.scrollWidth > innerWidth`), false);
      console.log('Workbench interactions verified'); clearTimeout(timeout); app.exit(0);
    } catch (error) { console.error(error); app.exit(1); }
  });
});
startShell();



