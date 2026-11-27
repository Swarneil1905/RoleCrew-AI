'use strict';
const { app, BrowserWindow } = require('electron');
const { startShell, setProtocolClient } = require('../../src/app/main/index.cjs');
const { desktopSupervisor, spawnCore } = require('../../src/app/main/spawn-core.cjs');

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
  if (command !== 'inspect') return;
  try {
    const contents = BrowserWindow.getAllWindows()[0].webContents;
    const result = await contents.executeJavaScript(`
      (async () => {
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

