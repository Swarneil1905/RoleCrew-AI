// Pixel gate for the v0.3 target screens (RD-01).
// Run: npm run test:screens --prefix src/app -- --compare --set v0.3
// Each target page and the app are rendered by the same Electron, with motion stilled, then compared with
// pixel-diff.cjs. Screens marked done in screens.json fail CI when they drift. Every run writes
// app, target and diff images to artifacts/screens/compare-v03/.
const assert = require('node:assert/strict');
const { test } = require('node:test');
const { mkdir, readFile, writeFile } = require('node:fs/promises');
const path = require('node:path');
const { createRequire } = require('node:module');
const { decode, encode, compare, diffImage } = require('./pixel-diff.cjs');
const { screens } = require('./v03-screens.cjs');

const appDir = path.resolve(__dirname, '../../src/app');
const appRequire = createRequire(path.join(appDir, 'package.json'));
const { _electron } = appRequire('playwright-core');
const targets = path.resolve(__dirname, '../../docs/design/mockups/v0.3');
const output = path.resolve(__dirname, '../../artifacts/screens/compare-v03');
const manifest = require(path.join(targets, 'screens.json'));
const flags = ['--disable-gpu', '--force-device-scale-factor=1'];

// Captures a window's contents with motion off, focus cleared and fonts loaded.
async function still(electron, select) {
  const png = await electron.evaluate(async ({ BrowserWindow }, select) => {
    const window = select.file ? new BrowserWindow({ show: true, x: -4000, y: -4000, width: 1440, height: 900, useContentSize: true, frame: false })
      : BrowserWindow.getAllWindows()[0];
    const contents = window.webContents;
    if (select.file) await window.loadFile(select.file); // load first: attaching before the first load stalls it
    if (!contents.debugger.isAttached()) contents.debugger.attach('1.3');
    await contents.debugger.sendCommand('Emulation.setEmulatedMedia', { features: [{ name: 'prefers-reduced-motion', value: 'reduce' }] });
    await contents.executeJavaScript(`document.activeElement?.blur(); document.fonts.ready.then(() => new Promise(r => setTimeout(r, 400)))`);
    const image = await contents.capturePage();
    if (select.file) window.destroy();
    return image.toPNG().toString('base64');
  }, select);
  return Buffer.from(png, 'base64');
}

async function write(name, kind, png) {
  await mkdir(output, { recursive: true });
  await writeFile(path.join(output, `${name}-${kind}.png`), png);
}

for (const { name, done } of manifest.screens) {
  const entry = screens[name];
  test(`v0.3 ${name}`, { timeout: 240000, skip: done ? false : 'its screen issue marks it done' }, async () => {
    assert.ok(entry, `${name} is marked done but tests/desktop/v03-screens.cjs has no entry for it`);
    const env = { ...process.env };
    delete env.ELECTRON_RUN_AS_NODE;
    const desktop = await _electron.launch({ args: [appDir, '--fixture', entry.fixture, ...flags], env });
    try {
      const page = await desktop.firstWindow();
      await desktop.evaluate(({ BrowserWindow }) => BrowserWindow.getAllWindows().forEach(w => { w.setPosition(-4000, -4000); w.setContentSize(1440, 900); }));
      page.setDefaultTimeout(30000);
      await page.locator('.status-bar > [data-status=health]:not([data-health=loading])').waitFor({ timeout: 180000 });
      await entry.open(page);
      const app = await still(desktop, {});
      const target = await still(desktop, { file: path.join(targets, name + '.html') });
      await write(name, 'app', app);
      await write(name, 'target', target);
      const result = compare(decode(app), decode(target));
      if (result.mask) await write(name, 'diff', encode(diffImage(decode(target), result.mask)));
      assert.ok(result.pass, `${name} differs from its v0.3 target: ${result.reason}. See artifacts/screens/compare-v03/${name}-diff.png`);
    } finally { await desktop.close(); }
  });
}

// Each target page loads offline at 1440 x 900 with its fonts. Runs even before any screen is done.
test('v0.3 target pages render at 1440 x 900', { timeout: 120000 }, async () => {
  const env = { ...process.env };
  delete env.ELECTRON_RUN_AS_NODE;
  const desktop = await _electron.launch({ executablePath: appRequire('electron'), args: [path.join(__dirname, 'blank-main.cjs'), ...flags], env });
  try {
    for (const { name } of manifest.screens) {
      const png = decode(await still(desktop, { file: path.join(targets, name + '.html') }));
      assert.equal(png.width, 1440, name);
      assert.equal(png.height, 900, name);
      let lit = 0;
      for (let i = 0; i < png.data.length; i += 4) if (png.data[i] + png.data[i + 1] + png.data[i + 2] > 300) lit++;
      assert.ok(lit > 2000, `${name}.html rendered without its text`);
      await write(name, 'target', encode(png));
    }
  } finally { await desktop.close(); }
});
