'use strict';
const { app } = require('electron');
const { startShell, setProtocolClient } = require('./index.cjs');
const { desktopSupervisor } = require('./spawn-core.cjs');
if (process.argv.some(arg => arg === '--fixture' || arg.startsWith('--fixture='))) {
  if (app.isPackaged) app.exit(64);
  else require('../../../tests/desktop/start-fixture.cjs').startFixture(app, process.argv);
} else if (require('./windows-updates.cjs').startWindowsUpdates(app)) {
  startShell(desktopSupervisor(app, setProtocolClient));
}

