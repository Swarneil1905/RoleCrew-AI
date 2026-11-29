'use strict';
const { spawn } = require('node:child_process');
const path = require('node:path');
const { containCore } = require('./windows-job.cjs');

function spawnCore(executable, args = []) {
  const child = spawn(executable, args, { windowsHide: true, stdio: ['pipe', 'pipe', 'ignore'] });
  try {
    // The host waits for bootstrap on stdin before opening the database or spawning agents.
    containCore(child);
  } catch (error) {
    child.kill();
    throw error;
  }
  return child;
}

function corePath(app) {
  return app.isPackaged
    ? path.join(process.resourcesPath, 'core', 'RoleCrew.Core.exe')
    : path.resolve(__dirname, '../../core/RoleCrew.Host/bin/Release/net10.0/RoleCrew.Core.exe');
}
function desktopSupervisor(app, publish, launch = spawnCore) {
  const { CoreSupervisor } = require('./core-supervisor.cjs');
  const { PipeClient } = require('./pipe-client.cjs');
  const { DesktopConnection } = require('./desktop-connection.cjs');
  const connection = new DesktopConnection();
  publish(connection);
  return new CoreSupervisor({
    profilePath: app.getPath('userData'),
    spawnCore: () => launch(corePath(app)),
    connect: ({ pipeName, launchToken }) => PipeClient.connect('\\\\.\\pipe\\' + pipeName, launchToken),
    publish: client => connection.attach(client)
  });
}

module.exports = { spawnCore, desktopSupervisor };

