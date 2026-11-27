const { app, BrowserWindow, session } = require('electron');
const path = require('node:path');

async function openWindow() {
  const window = new BrowserWindow({
    title: 'RoleCrew AI',
    width: 1280,
    height: 800,
    webPreferences: {
      preload: path.join(__dirname, '../preload/index.cjs'),
      contextIsolation: true,
      sandbox: true,
      nodeIntegration: false,
    },
  });
  window.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  window.webContents.on('will-navigate', event => event.preventDefault());
  await window.loadFile(path.join(__dirname, '../renderer/index.html'));
}

app.whenReady().then(async () => {
  session.defaultSession.setPermissionRequestHandler((_contents, _permission, respond) => respond(false));
  await openWindow();
}).catch(error => {
  console.error(error);
  app.exit(1);
});

app.on('window-all-closed', () => app.quit());
