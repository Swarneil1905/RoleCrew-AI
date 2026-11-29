'use strict';
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { startShell, setProtocolClient } = require('../../src/app/main/index.cjs');
const { desktopSupervisor, spawnCore } = require('../../src/app/main/spawn-core.cjs');

// This directory is outside the electron-builder files allowlist.
function startFixture(app, args) {
  const index = args.findIndex(arg => arg === '--fixture' || arg.startsWith('--fixture='));
  const name = args[index] === '--fixture' ? args[index+1] : args[index].slice('--fixture='.length);
  if (!['bug-fix-waiting','analyst-debate-done','empty-profile','core-offline'].includes(name))
    throw new Error('Unknown UI fixture: ' + name);
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'rolecrew-ui-fixture-'));
  app.setPath('userData', profile);
  app.setPath('sessionData', profile);
  startShell(name === 'core-offline' ? undefined : desktopSupervisor(app, setProtocolClient,
    executable => spawnCore(executable, ['--fixture', name])));
}
module.exports = { startFixture };
