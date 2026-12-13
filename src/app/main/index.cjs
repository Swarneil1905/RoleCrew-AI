const { app, BrowserWindow, dialog, ipcMain, Menu, session } = require('electron');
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

// The first-launch flag travels as a query on the same file, so compare the document, not the full URL.
function sameDocument(url) {
  const frame = new URL(url), expected = pathToFileURL(page);
  return frame.protocol === expected.protocol && frame.pathname === expected.pathname;
}

function requireWorkbenchFrame(event) {
  if (!window || event.sender !== window.webContents ||
      event.senderFrame !== window.webContents.mainFrame ||
      !sameDocument(event.senderFrame.url))
    throw new Error('Untrusted renderer frame.');
}

let diagnostics;
ipcMain.handle('rolecrew:diagnostics', async (event, action, value) => {
  requireWorkbenchFrame(event);
  if (action === 'read') return diagnostics.snapshot();
  if (action === 'consent') return diagnostics.setEnabled(value);
  // The core writes unexpected failures here (QA-01); opening the folder needs no diagnostics consent.
  if (action === 'logs') {
    const logs = require('node:path').join(app.getPath('userData'), 'logs');
    require('node:fs').mkdirSync(logs, { recursive: true });
    const problem = await require('electron').shell.openPath(logs);
    if (problem) throw new Error('Could not open the logs folder: ' + problem);
    return { path: logs };
  }
  const current = diagnostics.snapshot();
  if (!current.enabled) throw new Error('Enable diagnostics first.');
  if (action === 'copy') require('electron').clipboard.writeText(JSON.stringify(current.report,null,2));
  else if (action === 'feedback') await require('electron').shell.openExternal('https://github.com/Swarneil1905/RoleCrew-AI/issues/new');
  else throw new Error('Unknown diagnostics action.');
  return current;
});

ipcMain.handle('rolecrew:choose-folder', async event => {
  requireWorkbenchFrame(event);
  const result = await dialog.showOpenDialog(window, { properties: ['openDirectory'] });
  return result.canceled ? null : result.filePaths[0];
});

ipcMain.handle('rolecrew:request', (event, method, params) => {
  requireWorkbenchFrame(event);
  if (typeof method !== 'string' || !rendererMethods.has(method))
    throw new Error('Unknown protocol method.');
  if (params === null || typeof params !== 'object' || Array.isArray(params))
    throw new TypeError('Invalid protocol parameters.');
  if (!protocolClient) throw new Error('Protocol client unavailable.');
  return protocolClient.request(method, params);
});

// The title bar holds the only menu (UI-40). Its View items (UI-54) and these keys keep the zoom and full screen the native
// menu had; Chromium handles the edit keys in inputs.
const windowActions = {
  zoomIn: contents => contents.setZoomLevel(contents.getZoomLevel() + 0.5),
  zoomOut: contents => contents.setZoomLevel(contents.getZoomLevel() - 0.5),
  zoomReset: contents => contents.setZoomFactor(textSize / 100),
  fullScreen: () => window.setFullScreen(!window.isFullScreen())
};
// Settings > Text size (UI-51) is the zoom that Actual size and Ctrl+0 return to.
let textSize = 100;
const zoomKeys = { '=': 'zoomIn', '+': 'zoomIn', '-': 'zoomOut', '0': 'zoomReset' };

ipcMain.handle('rolecrew:window', (event, action, value) => {
  requireWorkbenchFrame(event);
  if (action === 'textSize') {
    if (![90, 100, 110, 125, 150].includes(value)) throw new Error('Unknown text size.');
    textSize = value;
    return windowActions.zoomReset(window.webContents);
  }
  if (!Object.hasOwn(windowActions, action)) throw new Error('Unknown window action.');
  windowActions[action](window.webContents);
});

async function openWindow() {
  // macOS needs its menu for the edit keys; RoleCrew ships for Windows only today.
  if (process.platform === 'win32') Menu.setApplicationMenu(null);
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
  window.webContents.setWindowOpenHandler(({ url }) => require('./external-links.cjs').openAllowed(url, require('electron').shell.openExternal));
  window.webContents.on('will-navigate', event => event.preventDefault());
  window.webContents.on('before-input-event', (event, input) => {
    if (input.type !== 'keyDown' || input.alt || input.meta) return;
    const action = input.control ? Object.hasOwn(zoomKeys, input.key) && zoomKeys[input.key] : input.key === 'F11' && !input.shift ? 'fullScreen' : undefined;
    if (!action) return;
    windowActions[action](window.webContents);
    event.preventDefault();
  });
  // The layout chooser is for real launches. Test and development runs skip it unless ROLECREW_FIRST_LAUNCH=1.
  const firstLaunch = app.isPackaged || process.env.ROLECREW_FIRST_LAUNCH === '1';
  await window.loadFile(page, firstLaunch ? { query: { firstLaunch: '1' } } : undefined);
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
    diagnostics = require('./diagnostics.cjs').openDiagnostics(app.getPath('userData'), require('../package.json').version);
    app.on('render-process-gone', (_event, contents, detail) => {
      if (window && !window.isDestroyed() && contents === window.webContents) diagnostics.rendererGone(detail.reason);
    });
    app.once('will-quit', () => diagnostics.close());
    session.defaultSession.setPermissionRequestHandler((_contents, _permission, respond) => respond(false));
    supervisor?.on('reconnecting', () => {
      diagnostics.coreReconnect();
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
