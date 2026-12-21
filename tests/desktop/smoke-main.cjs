const assert = require('node:assert/strict');
const { app, BrowserWindow } = require('electron');
const { EventEmitter } = require('node:events');
const path = require('node:path');

const timeout = setTimeout(() => app.exit(1), 20000);
app.once('browser-window-created', (_event, window) => {
  const contents = window.webContents;
  contents.once('preload-error', (_event, _path, error) => {
    console.error(error);
    app.exit(1);
  });
  contents.once('did-finish-load', async () => {
    try {
      const preferences = contents.getLastWebPreferences();
      assert.equal(preferences.contextIsolation, true);
      assert.equal(preferences.nodeIntegration, false);
      assert.equal(preferences.sandbox, true);
      const result = await contents.executeJavaScript(`
        new Promise(resolve => {
          function inspect() {
            const heading = document.querySelector('main h1');
            if (heading) resolve({
              heading: heading.textContent,
              require: typeof require,
              process: typeof process,
              electron: typeof window.electron,
              clientKeys: Object.keys(window.rolecrew || {}).sort(),
              policy: document.querySelector('meta[http-equiv="Content-Security-Policy"]').content,
            });
            else requestAnimationFrame(inspect);
          }
          inspect();
        })
      `);
      assert.equal(result.heading, 'What should your crew work on?');
      await contents.executeJavaScript("document.querySelector('.rc-brand img').decode()");
      assert.equal(result.require, 'undefined');
      assert.equal(result.process, 'undefined');
      assert.equal(result.electron, 'undefined');
      assert.deepEqual(result.clientKeys, ['request', 'subscribe']);
      assert.match(result.policy, /script-src 'self'/);
      assert.doesNotMatch(result.policy, /https?:/);
      const csp = await contents.executeJavaScript(`
        new Promise(resolve => {
          document.addEventListener('securitypolicyviolation', event => resolve(event.violatedDirective), { once: true });
          const script = document.createElement('script');
          script.src = 'data:text/javascript,window.remoteScriptRan=true';
          document.head.append(script);
        })
      `);
      assert.equal(csp, 'script-src-elem');
      assert.equal(await contents.executeJavaScript('window.remoteScriptRan'), undefined);
      const requests = await contents.executeJavaScript(`
        Promise.all([
          window.rolecrew.request('system.hello', {}).then(() => 'allowed', error => error.message),
          window.rolecrew.request('rpc.cancel', {}).then(() => 'allowed', error => error.message),
          window.rolecrew.request('system.ping', {}).then(() => 'allowed', error => error.message),
          window.rolecrew.request('system.ping', null).then(() => 'allowed', error => error.message),
        ])
      `);
      assert.match(requests[0], /Unknown protocol method/);
      assert.match(requests[1], /Unknown protocol method/);
      assert.match(requests[2], /Protocol client unavailable/);
      assert.match(requests[3], /Invalid protocol parameters/);
      const foreignWindow = new BrowserWindow({ show: false, webPreferences: {
        preload: path.join(__dirname, '../../src/app/dist/preload.cjs'),
        contextIsolation: true,
        sandbox: true,
        nodeIntegration: false,
      } });
      try {
        await foreignWindow.loadURL(contents.getURL());
        const rejected = await foreignWindow.webContents.executeJavaScript(`
          window.rolecrew.request('system.ping', {}).then(() => 'allowed', error => error.message)
        `);
        assert.match(rejected, /Untrusted renderer frame/);
        assert.match(await foreignWindow.webContents.executeJavaScript(
          "window.rolecrewDiagnostics.setEnabled(true).then(()=>'allowed',error=>error.message)"), /Untrusted renderer frame/);
      } finally {
        foreignWindow.destroy();
      }
      const client = new EventEmitter();
      client.request = async (method, params) => ({ method, params });
      setProtocolClient(client);
      assert.deepEqual(await contents.executeJavaScript(`window.rolecrew.request('system.ping', {})`),
        { method: 'system.ping', params: {} });
      await contents.executeJavaScript(`window.testBatch = new Promise(resolve => window.rolecrew.subscribe(resolve)); true`);
      client.emit('batch', { sequence: 1 });
      assert.deepEqual(await contents.executeJavaScript('window.testBatch'), { sequence: 1 });
      await contents.executeJavaScript(`document.querySelector('button[aria-label=Settings]').click()`);
      const until = predicate => contents.executeJavaScript(`new Promise(resolve=>{
        function check(){ if (${predicate}) resolve(true); else requestAnimationFrame(check); } check();
      })`);
      await until('document.querySelector(".settings-nav")');
      await contents.executeJavaScript(`[...document.querySelectorAll('.settings-nav button')].find(b => b.textContent === 'Privacy and data').click()`);
      const toggle = 'document.querySelector("section[aria-labelledby=diagnostics-heading] input")';
      await until(toggle+' && !'+toggle+'.disabled');
      assert.equal(await contents.executeJavaScript(toggle+'.checked'),false);
      assert.match(await contents.executeJavaScript("window.rolecrewDiagnostics.copy().catch(e=>e.message)"),/Enable diagnostics first/);
      await contents.executeJavaScript(toggle+'.click()');
      await until('document.querySelector("pre[aria-label]") && '+toggle+'.checked && !'+toggle+'.disabled');
      const report = await contents.executeJavaScript('JSON.parse(document.querySelector("pre[aria-label=\'Diagnostic report\']").textContent)');
      assert.deepEqual(Object.keys(report).sort(),['coreReconnects','rendererFailures','sessions','uncleanExits','version']);
      await contents.executeJavaScript(toggle+'.click()');
      await until('!'+toggle+'.checked && !'+toggle+'.disabled');
      assert.deepEqual(await contents.executeJavaScript('window.rolecrewDiagnostics.read()'),{enabled:false});
      console.log('RoleCrew renderer verified');
      clearTimeout(timeout);
      app.exit(0);
    } catch (error) {
      console.error(error);
      app.exit(1);
    }
  });
});

const { startShell, setProtocolClient } = require('../../src/app/main/index.cjs');
startShell();
