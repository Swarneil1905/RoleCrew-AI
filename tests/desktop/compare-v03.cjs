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
const { decode, encode, compare, diffImage, sideBySide } = require('./pixel-diff.cjs');
const { screens } = require('./v03-screens.cjs');

const appDir = path.resolve(__dirname, '../../src/app');
const appRequire = createRequire(path.join(appDir, 'package.json'));
const { _electron } = appRequire('playwright-core');
const targets = path.resolve(__dirname, '../../docs/design/mockups/v0.3');
const output = path.resolve(__dirname, '../../artifacts/screens/compare-v03');
const pairs = path.resolve(__dirname, '../../artifacts/screens/compare');
const manifest = require(path.join(targets, 'screens.json'));
const flags = ['--disable-gpu', '--force-device-scale-factor=1'];

// Captures a page at 1440 x 900 CSS pixels with motion off, focus cleared and fonts loaded.
// Viewport emulation sets the size, so the runner's screen size does not matter.
async function still(page) {
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.evaluate(() => { document.activeElement?.blur(); return document.fonts.ready.then(() => new Promise(r => setTimeout(r, 400))); });
  return page.screenshot({ animations: 'disabled', scale: 'css', caret: 'hide' });
}

// Opens a target page in its own window of the running Electron and returns its Playwright page.
async function targetPage(electron, file) {
  const url = require('node:url').pathToFileURL(file).href;
  const opened = electron.waitForEvent('window', page => page.url() === url);
  await electron.evaluate(({ BrowserWindow }, url) => {
    const window = new BrowserWindow({ show: true, x: -4000, y: -4000, width: 1440, height: 900, useContentSize: true, frame: false });
    window.loadURL(url);
  }, url);
  const page = await opened;
  await page.waitForLoadState('load');
  return page;
}

async function write(name, kind, png) {
  await mkdir(output, { recursive: true });
  await writeFile(path.join(output, `${name}-${kind}.png`), png);
}

// Crops a decoded image to [x, y, width, height].
function crop(image, [x, y, w, h]) {
  const data = new Uint8Array(w * h * 4);
  for (let row = 0; row < h; row++) data.set(image.data.subarray(((y + row) * image.width + x) * 4, ((y + row) * image.width + x + w) * 4), row * w * 4);
  return { width: w, height: h, data };
}

for (const { name, target: targetName = name, regions, done } of manifest.screens) {
  const entry = screens[name];
  test(`v0.3 ${name}`, { timeout: 240000, skip: done ? false : 'its screen issue marks it done' }, async () => {
    assert.ok(entry, `${name} is marked done but tests/desktop/v03-screens.cjs has no entry for it`);
    const env = { ...process.env };
    delete env.ELECTRON_RUN_AS_NODE;
    const desktop = await _electron.launch({ args: [appDir, '--fixture', entry.fixture, ...flags], env });
    try {
      const page = await desktop.firstWindow();
      await desktop.evaluate(({ BrowserWindow }) => BrowserWindow.getAllWindows().forEach(w => w.setPosition(-4000, -4000)));
      page.setDefaultTimeout(30000);
      await page.setViewportSize({ width: 1440, height: 900 });
      // A fixture that dates its runs (mockup-v03) names the moment the canvas shows; ages and clocks are read against it.
      // Windows ignores TZ, so a screen that shows clock times sets the page's zone through the DevTools protocol.
      if (entry.timezone) await (await page.context().newCDPSession(page)).send('Emulation.setTimezoneOverride', { timezoneId: entry.timezone });
      const settled = () => page.locator('.status-bar > [data-status=health]:not([data-health=loading])').waitFor({ timeout: 180000 });
      // The reload that applies the clock waits until the core is up: on a slow runner, reloading mid-start closed the window.
      await settled();
      if (entry.clock) { await page.clock.setFixedTime(new Date(entry.clock)); await page.reload(); await settled(); }
      await entry.open(page, desktop);
      const app = await still(page);
      if (entry.verify) await entry.verify(page, desktop);
      const target = await still(await targetPage(desktop, path.join(targets, targetName + '.html')));
      await write(name, 'app', app);
      await write(name, 'target', target);
      const actual = decode(app), expected = decode(target);
      if (!regions) {
        await mkdir(pairs, { recursive: true });
        await writeFile(path.join(pairs, name + '.png'), encode(sideBySide(actual, expected)));
      }
      // A screen issue that lands before its whole screen can gate only the regions it finished, such as the shell.
      for (const [index, region] of (regions ?? [null]).entries()) {
        const a = region ? crop(actual, region) : actual, t = region ? crop(expected, region) : expected;
        const label = region ? `${name}-region${index + 1}` : name;
        const result = compare(a, t);
        console.log(`${label} ${result.pass ? 'PASS' : 'FAIL'} ${result.changed} changed pixels of ${a.width * a.height}`);
        if (result.mask) await write(label, 'diff', encode(diffImage(t, result.mask)));
        assert.ok(result.pass, `${label} differs from its v0.3 target: ${result.reason}. See artifacts/screens/compare-v03/${label}-diff.png`);
      }
    } finally { await desktop.close(); }
  });
}

// Each target page loads offline at 1440 x 900 with its fonts. Runs even before any screen is done.
test('v0.3 target pages render at 1440 x 900', { timeout: 120000 }, async () => {
  const env = { ...process.env };
  delete env.ELECTRON_RUN_AS_NODE;
  const desktop = await _electron.launch({ executablePath: appRequire('electron'), args: [path.join(__dirname, 'blank-main.cjs'), ...flags], env });
  try {
    for (const { name } of manifest.screens.filter(screen => !screen.target)) {
      const png = decode(await still(await targetPage(desktop, path.join(targets, name + '.html'))));
      assert.equal(png.width, 1440, name);
      assert.equal(png.height, 900, name);
      let lit = 0;
      for (let i = 0; i < png.data.length; i += 4) if (png.data[i] + png.data[i + 1] + png.data[i + 2] > 300) lit++;
      assert.ok(lit > 2000, `${name}.html rendered without its text`);
      await write(name, 'target', encode(png));
    }
  } finally { await desktop.close(); }
});
