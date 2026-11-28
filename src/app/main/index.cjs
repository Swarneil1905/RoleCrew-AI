const { app, BrowserWindow, ipcMain, session } = require('electron');
const path = require('node:path');
const { pathToFileURL } = require('node:url');
const page = path.join(__dirname, '../renderer/index.html');
const { methods } = require('../protocol/generated/methods.cjs');

const rendererMethods = new Set(methods.filter(method =>
  !['system.hello', 'system.shutdown', 'rpc.cancel'].includes(method)));
let window;
let protocolClient;

function forwardBatch(batch) {
  if (window && !window.isDestroyed()) window.webContents.send('rolecrew:batch', batch);
}

function setProtocolClient(client) {
  protocolClient?.off('batch', forwardBatch);
  protocolClient = client;
  client?.on('batch', forwardBatch);
}

ipcMain.handle('rolecrew:request', (event, method, params) => {
  if (!window || event.sender !== window.webContents ||
      event.senderFrame !== window.webContents.mainFrame ||
      event.senderFrame.url !== pathToFileURL(page).href)
    throw new Error('Untrusted renderer frame.');
  if (typeof method !== 'string' || !rendererMethods.has(method))
    throw new Error('Unknown protocol method.');
  if (params === null || typeof params !== 'object' || Array.isArray(params))
    throw new TypeError('Invalid protocol parameters.');
  if (!protocolClient) throw new Error('Protocol client unavailable.');
  return protocolClient.request(method, params);
});

async function openWindow() {
  window = new BrowserWindow({
    title: 'RoleCrew AI',
    icon: path.join(__dirname, '../brand/rolecrew.png'),
    width: 1280,
    height: 800,
    show: !(app.isPackaged && app.commandLine.hasSwitch('rolecrew-update-probe')),
    webPreferences: {
      preload: path.join(__dirname, '../dist/preload.cjs'),
      contextIsolation: true,
      sandbox: true,
      nodeIntegration: false,
    },
  });
  window.webContents.on('did-start-navigation', details => {
    if (details.isMainFrame && !details.isSameDocument) protocolClient?.resetSubscriptions?.();
  });
  window.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  window.webContents.on('will-navigate', event => event.preventDefault());
  await window.loadFile(page);
}

function startShell(supervisor) {
  if (!app.requestSingleInstanceLock()) {
    app.quit();
    return;
  }
  app.on('second-instance', () => {
    if (!window || window.isDestroyed()) return;
    if (window.isMinimized()) window.restore();
    window.show();
    window.focus();
  });
  let shutdown;
  let stopped = false;
  app.on('before-quit', event => {
    if (!supervisor || stopped) return;
    event.preventDefault();
    shutdown ??= supervisor.stop().finally(() => { stopped = true; app.quit(); });
  });
  app.whenReady().then(async () => {
    session.defaultSession.setPermissionRequestHandler((_contents, _permission, respond) => respond(false));
    supervisor?.on('reconnecting', () => {
      if (window && !window.isDestroyed()) window.setTitle('RoleCrew AI · Reconnecting to core');
    });
    supervisor?.on('online', () => {
      if (window && !window.isDestroyed()) window.setTitle('RoleCrew AI');
    });
    supervisor?.start();
    await openWindow();
  }).catch(() => { app.quit(); });
  app.on('window-all-closed', () => app.quit());
}

module.exports = { startShell, setProtocolClient };
