'use strict';
const { app } = require('electron');
const { startShell, setProtocolClient } = require('./index.cjs');
const { desktopSupervisor } = require('./spawn-core.cjs');
startShell(desktopSupervisor(app, setProtocolClient));

