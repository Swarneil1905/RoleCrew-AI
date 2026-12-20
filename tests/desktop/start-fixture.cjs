'use strict';
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { spawn } = require('node:child_process');
const { startShell, setProtocolClient } = require('../../src/app/main/index.cjs');
const { desktopSupervisor, spawnCore } = require('../../src/app/main/spawn-core.cjs');

// This directory is outside the electron-builder files allowlist.
function startFixture(app, args) {
  const index = args.findIndex(arg => arg === '--fixture' || arg.startsWith('--fixture='));
  const name = args[index] === '--fixture' ? args[index+1] : args[index].slice('--fixture='.length);
  if (!['bug-fix-waiting','analyst-debate-done','empty-profile','core-offline','showcase','mockup-v02','mockup-v03'].includes(name))
    throw new Error('Unknown UI fixture: ' + name);
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'rolecrew-ui-fixture-'));
  // Chromium may hold profile files until its process exits. EOF on this pipe also handles a crash.
  const cleanup = spawn(process.execPath, [path.join(__dirname, 'remove-fixture.cjs'), profile], {
    windowsHide:true, detached:true, stdio:['pipe','ignore','ignore'],
    env:{ELECTRON_RUN_AS_NODE:'1', SystemRoot:process.env.SystemRoot, TEMP:os.tmpdir(), TMP:os.tmpdir()}
  });
  cleanup.stdin.on('error', () => {});
  cleanup.stdin.unref();
  cleanup.unref();
  app.setPath('userData', profile);
  app.setPath('sessionData', profile);
  const supervisor = name === 'core-offline' ? undefined : desktopSupervisor(app, setProtocolClient,
    executable => spawnCore(executable, ['--fixture', name]));
  // A fixture core seeds its runs before it says READY. The app's 10 s wait would kill it half way on a slow runner,
  // and the restart then keeps the half-seeded profile.
  if (supervisor) supervisor.timeoutMs = 120000;
  startShell(supervisor);
}
module.exports = { startFixture };
