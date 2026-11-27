const assert = require('node:assert/strict');
const { app } = require('electron');

const timeout = setTimeout(() => app.exit(1), 20000);
app.once('browser-window-created', (_event, window) => {
  const contents = window.webContents;
  contents.once('preload-error', (_event, _path, error) => {
    console.error(error);
    app.exit(1);
  });
  contents.once('did-finish-load', async () => {
    try {
      const result = await contents.executeJavaScript(`
        new Promise(resolve => {
          function inspect() {
            const heading = document.querySelector('main h1');
            if (heading) resolve([heading.textContent, typeof require, typeof process]);
            else requestAnimationFrame(inspect);
          }
          inspect();
        })
      `);
      assert.deepEqual(result, ['RoleCrew AI', 'undefined', 'undefined']);
      console.log('RoleCrew renderer verified');
      clearTimeout(timeout);
      app.exit(0);
    } catch (error) {
      console.error(error);
      app.exit(1);
    }
  });
});

require('../../src/app/main/index.cjs');
