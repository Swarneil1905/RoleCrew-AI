const { app, BrowserWindow, ipcMain, session } = require('electron');
const path = require('node:path');
const { pathToFileURL } = require('node:url');
const page = path.join(__dirname, '../renderer/index.html');
const { methods } = require('../protocol/generated/methods.cjs');

const rendererMethods = new Set(methods.filter(method =>
  !['system.hello', 'system.shutdown', 'rpc.cancel'].includes(method)));
let window;
let protocolClient;

function setProtocolClient(client) {
  protocolClient = client;
  client.on('batch', batch => {
    if (window && !window.isDestroyed()) window.webContents.send('rolecrew:batch', batch);
  });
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
    width: 1280,
    height: 800,
    webPreferences: {
      preload: path.join(__dirname, '../dist/preload.cjs'),
      contextIsolation: true,
      sandbox: true,
      nodeIntegration: false,
    },
  });
  window.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  window.webContents.on('will-navigate', event => event.preventDefault());
  await window.loadFile(page);
}

app.whenReady().then(async () => {
  session.defaultSession.setPermissionRequestHandler((_contents, _permission, respond) => respond(false));
  await openWindow();
}).catch(error => {
  console.error(error);
  app.exit(1);
});

app.on('window-all-closed', () => app.quit());

module.exports = { setProtocolClient };
