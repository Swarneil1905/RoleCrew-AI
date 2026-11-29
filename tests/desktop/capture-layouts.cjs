const assert = require('node:assert/strict');
const { mkdirSync, writeFileSync } = require('node:fs');
const path = require('node:path');

// Capture the same selected run in every layout and palette, independently of monitor DPI.
module.exports = async function captureLayouts({ contents, js, until, click }) {
  const directory = path.resolve(__dirname, '../../artifacts/ui-screens/layout-theme');
  mkdirSync(directory, { recursive: true });
  const debuggerClient = contents.debugger;
  debuggerClient.attach('1.3');
  try {
    for (const [width, height] of [[1280, 800], [1920, 1080]]) {
      await debuggerClient.sendCommand('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: false });
      for (const layout of ['Workbench', 'Native']) {
        await click(layout);
        for (const theme of ['dark', 'light']) {
          await js('document.querySelector("nav button[aria-label=Settings]").click()');
          await js(`(() => {
            const select = [...document.querySelectorAll('label')].find(label => label.firstChild.textContent === 'Theme').querySelector('select');
            select.value = '${theme}';
            select.dispatchEvent(new Event('change', {bubbles:true}));
          })()`);
          await until(`document.documentElement.dataset.theme === '${theme}'`);
          assert.equal(await js("document.querySelector('.layout-switch [aria-pressed=true]').textContent.trim()"), layout);
          await js('document.querySelector("nav button[aria-label=Runs]").click()');
          await until(`document.querySelector('.run-heading h1')?.textContent === 'Second independent run'`);
          assert.equal(await js("!!document.querySelector('.analyst-runs')"), layout === 'Native');
          assert.equal(await js('getComputedStyle(document.documentElement).colorScheme'), theme);
          await js('new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))');
          await js('Promise.all(document.getAnimations().filter(a => a instanceof CSSTransition).map(a => a.finished.catch(() => {}))).then(() => true)');
          const { data } = await debuggerClient.sendCommand('Page.captureScreenshot', {format:'png'});
          const bytes = Buffer.from(data, 'base64');
          assert.equal(bytes.readUInt32BE(16), width);
          assert.equal(bytes.readUInt32BE(20), height);
          writeFileSync(path.join(directory, `${layout.toLowerCase()}-${theme}-${width}x${height}.png`), bytes);
        }
      }
    }
  } finally {
    await debuggerClient.sendCommand('Emulation.clearDeviceMetricsOverride');
    debuggerClient.detach();
  }
};
