// An Electron main process with no window, for tests that only render files (compare-v03.cjs).
const { app } = require('electron');
app.on('window-all-closed', () => {});
app.whenReady();
