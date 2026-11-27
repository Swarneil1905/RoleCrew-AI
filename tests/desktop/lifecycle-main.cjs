'use strict';
const { app, BrowserWindow } = require('electron');
const { startShell, setProtocolClient } = require('../../src/app/main/index.cjs');
const { desktopSupervisor, spawnCore } = require('../../src/app/main/spawn-core.cjs');

const pageReady = new Promise(resolve => app.once('browser-window-created', (_event, window) => {
  window.webContents.once('did-finish-load', resolve);
}));
let child;
const supervisor = desktopSupervisor(app, setProtocolClient, executable => {
  child = spawnCore(executable);
  return child;
});
app.on('second-instance', () => process.send('reused'));
supervisor.on('online', () => process.send('online'));
supervisor.on('reconnecting', () => process.send('reconnecting'));
process.on('message', async command => {
  if (command === 'crash') child.kill();
  if (command === 'quit') app.quit();
  if (command === 'follow') {
    const contents = BrowserWindow.getAllWindows()[0].webContents;
    const cursor = await contents.executeJavaScript(`
      (async () => {
      const run = await window.rolecrew.request('runs.get', { runId: 'sales' });
      window.recoverySeen = new Promise(resolve => {
        const unsubscribe = window.rolecrew.subscribe(batch => {
          const update = batch.params.events.find(item => item.type === 'run.state_changed' && item.payload.to === 'needs_reconciliation');
          if (update) { unsubscribe(); resolve(update.seq); }
        });
      });
      window.followedRun = await window.rolecrew.request('events.subscribe', { runId: 'sales', afterSeq: run.lastSeq });
      return run.lastSeq;
      })()
    `);
    process.send({ followingAt: cursor });
    return;
  }
  if (command === 'await-recovery') {
    const contents = BrowserWindow.getAllWindows()[0].webContents;
    const seq = await contents.executeJavaScript(`
      window.recoverySeen.then(async seq => { await window.rolecrew.request('events.unsubscribe', window.followedRun); return seq; })
    `);
    process.send({ recoveredAt: seq });
    return;
  }
  if (command !== 'inspect') return;
  try {
    await pageReady;
    const contents = BrowserWindow.getAllWindows()[0].webContents;
    const result = await contents.executeJavaScript(`
      (async () => {
        while (!document.querySelector('main h1')) await new Promise(resolve => requestAnimationFrame(resolve));
        await window.rolecrew.request('system.ping', {});
        const saved = new Promise(resolve => {
          const unsubscribe = window.rolecrew.subscribe(batch => {
            const item = batch.params.events.find(event => event.eventId === 'saved');
            if (item) { unsubscribe(); resolve(item.payload.text); }
          });
        });
        const sub = await window.rolecrew.request('events.subscribe', { runId: 'sales', afterSeq: 2 });
        const message = await saved;
        await window.rolecrew.request('events.unsubscribe', sub);
        return { heading: document.querySelector('h1').textContent, message };
      })()
    `);
    process.send({ ...result, pid: child.pid });
  } catch { process.send('inspection failed'); }
});
startShell(supervisor);

