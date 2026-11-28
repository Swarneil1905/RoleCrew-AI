'use strict';
const { app } = require('electron');
const { startShell, setProtocolClient } = require('./index.cjs');
const { desktopSupervisor } = require('./spawn-core.cjs');
if (require('./windows-updates.cjs').startWindowsUpdates(app)) {
  startShell(desktopSupervisor(app, setProtocolClient));
}

