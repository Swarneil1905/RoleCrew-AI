'use strict';
const fs = require('node:fs');
const path = require('node:path');
const { spawn } = require('node:child_process');
const { setTimeout: delay } = require('node:timers/promises');

function startWindowsUpdates(app) {
  if (process.platform !== 'win32' || !app.isPackaged) return true;
  if (app.commandLine.hasSwitch('rolecrew-update-probe')) {
    const version = app.commandLine.getSwitchValue('rolecrew-update-probe');
    if (app.getVersion() !== version || !app.commandLine.hasSwitch('user-data-dir')) {
      app.exit(1);
      return false;
    }
    const timeout = setTimeout(() => app.exit(1), 45000);
    app.once('browser-window-created', (_event, window) => {
      window.webContents.once('did-finish-load', async () => {
        try {
          while (!window.isDestroyed()) {
            const online = await window.webContents.executeJavaScript(
              "Array.from(document.querySelectorAll('.workbench button')).some(b => b.textContent.trim() === 'Core connected')");
            if (online) { clearTimeout(timeout); app.exit(73); return; }
            await delay(250);
          }
        } catch { app.exit(1); }
      });
    });
    return true;
  }
  const worker = path.join(process.resourcesPath, 'update', 'windows-update.ps1');
  if (!fs.existsSync(worker)) return true; // Unsigned previews have no release feed.
  const lock = path.join(process.env.LOCALAPPDATA, 'RoleCrew AI', 'Updates', 'install.lock');
  try {
    fs.closeSync(fs.openSync(lock, 'r'));
  } catch (error) {
    if (error.code !== 'ENOENT') { app.exit(0); return false; }
  }
  app.once('will-quit', () => {
    if (!app.hasSingleInstanceLock()) return;
    const powershell = path.join(process.env.SystemRoot, 'System32', 'WindowsPowerShell', 'v1.0', 'powershell.exe');
    const child = spawn(powershell, ['-NoLogo', '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'RemoteSigned', '-File', worker,
      '-AppPath', process.execPath, '-CurrentVersion', app.getVersion(), '-ParentPid', String(process.pid)],
    { detached: true, stdio: 'ignore', windowsHide: true });
    child.on('error', () => {}); // Update service availability must not prevent a normal shutdown.
    child.unref();
  });
  return true;
}

module.exports = { startWindowsUpdates };

