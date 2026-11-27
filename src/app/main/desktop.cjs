'use strict';
const { app } = require('electron');
const { startShell, setProtocolClient } = require('./index.cjs');
const { CoreSupervisor } = require('./core-supervisor.cjs');
const { PipeClient } = require('./pipe-client.cjs');
const { corePath, spawnCore } = require('./spawn-core.cjs');

const supervisor = new CoreSupervisor({
  profilePath: app.getPath('userData'),
  spawnCore: () => spawnCore(corePath(app)),
  connect: ({ pipeName, launchToken }) => PipeClient.connect('\\\\.\\pipe\\' + pipeName, launchToken),
  publish: setProtocolClient
});
startShell(supervisor);

