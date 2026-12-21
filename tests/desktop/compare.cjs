// Captures each v0.2 target screen in fixture mode at 1440 x 900 and writes `app | target` images (UI-49).
// Run: npm run test:screens -- --compare --set v0.2   (images land in artifacts/screens/compare-v02/). Not a pixel gate: a person reads the images.
const assert = require('node:assert/strict');
const { test } = require('node:test');
const { mkdir, readFile, writeFile } = require('node:fs/promises');
const path = require('node:path');
const { createRequire } = require('node:module');
const appDir = path.resolve(__dirname, '../../src/app');
const { _electron } = createRequire(path.join(appDir, 'package.json'))('playwright-core');
const targets = path.resolve(__dirname, '../../docs/design/mockups/archive/v0.2');
const output = path.resolve(__dirname, '../../artifacts/screens/compare-v02');

const native = page => page.locator('.titlebar').getByRole('button', { name: 'Native', exact: true }).click()
  .then(() => page.locator('.workbench.analyst').waitFor());
const nav = (page, name) => page.locator('nav').getByRole('button', { name }).click();
const run = page => page.locator('.run-row', { hasText: 'CSV import drops' }).click().then(() => page.locator('.approval-card.awaiting').waitFor());
const tab = (page, id, ready) => run(page).then(() => page.locator('#Run-' + id).click()).then(() => page.locator(ready).first().waitFor());

// target file, fixture, steps that put the app in the same state as the target.
const screens = [
  ['01-main', 'mockup-v02', page => run(page)],
  ['02-diff', 'mockup-v02', page => tab(page, 'diff', '.diff-file')],
  ['03-inspector', 'mockup-v02', page => tab(page, 'inspector', '.run-inspector .span-list [role=treeitem]')],
  ['04-new-run', 'mockup-v02', page => page.getByRole('button', { name: /^[＋+\s]*New run$/ }).first().click().then(() => page.getByRole('radio', { name: /Analyst debate/ }).waitFor())],
  ['05-crew', 'mockup-v02', page => nav(page, 'Crews').then(() => page.getByRole('button', { name: 'Edit crew Bug fix' }).waitFor())],
  ['06-models', 'mockup-v02', page => nav(page, 'Models').then(() => page.locator('[data-provider-row=ollama] .provider-status').waitFor())],
  ['07-settings', 'mockup-v02', page => nav(page, 'Settings').then(() => page.getByRole('heading', { name: 'Settings', exact: true }).waitFor())],
  ['08-native', 'mockup-v02', async page => { await native(page); await page.locator('.analyst-runs tbody button', { hasText: 'CSV import drops' }).click(); }],
];

async function sideBySide(desktop, app, target, file) {
  const png = bytes => 'data:image/png;base64,' + bytes.toString('base64');
  const data = await desktop.evaluate(async ({ BrowserWindow }, [left, right]) => {
    const window = new BrowserWindow({ show: false, width: 1840, height: 575, useContentSize: true, webPreferences: { offscreen: true } });
    await window.loadURL('data:text/html,' + encodeURIComponent(`<body style="margin:0;background:#888;display:flex;gap:16px;overflow:hidden">
      <img src="${left}" width=912 height=570><img src="${right}" width=912 height=570></body>`));
    await window.webContents.executeJavaScript('Promise.all([...document.images].map(i => i.decode())).then(() => new Promise(r => setTimeout(r, 300)))');
    const image = await window.webContents.capturePage();
    window.destroy();
    return image.toPNG().toString('base64');
  }, [png(app), png(target)]);
  assert.ok(data.length > 60000, 'the side-by-side image is not blank');
  await writeFile(file, Buffer.from(data, 'base64'));
}

for (const [name, fixture, steps] of screens) {
  test('Compare ' + name, { timeout: 240000 }, async () => {
    const env = { ...process.env };
    delete env.ELECTRON_RUN_AS_NODE;
    const desktop = await _electron.launch({ args: [appDir, '--fixture', fixture, '--disable-gpu', '--force-device-scale-factor=1'], env });
    try {
      const page = await desktop.firstWindow();
      await desktop.evaluate(({ BrowserWindow }) => BrowserWindow.getAllWindows().forEach(w => w.setPosition(-4000, -4000)));
      page.setDefaultTimeout(30000);
      await page.setViewportSize({ width: 1440, height: 900 });
      await page.locator('.status-bar > [data-status=health]:not([data-health=loading])', { hasText: 'Core connected' }).waitFor({ timeout: 180000 }); // the fixture core seeds its runs first
      await steps(page);
      await page.evaluate(() => document.fonts.ready);
      await mkdir(output, { recursive: true });
      const app = await page.screenshot({ animations: 'disabled', scale: 'css' });
      assert.equal(app.readUInt32BE(16), 1440);
      assert.equal(app.readUInt32BE(20), 900);
      await sideBySide(desktop, app, await readFile(path.join(targets, name + '.png')), path.join(output, name + '.png'));
    } finally { await desktop.close(); }
  });
}
