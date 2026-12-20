// Keyboard and focus checks for the v0.3 components (RD-03), run against the component gallery.
const assert = require('node:assert/strict');
const { test } = require('node:test');
const path = require('node:path');
const { pathToFileURL } = require('node:url');
const { createRequire } = require('node:module');
const { buildGallery } = require('./build-gallery.cjs');

const appDir = path.resolve(__dirname, '../../src/app');
const appRequire = createRequire(path.join(appDir, 'package.json'));
const { _electron } = appRequire('playwright-core');

test('components work from the keyboard', { timeout: 120000 }, async () => {
  const env = { ...process.env };
  delete env.ELECTRON_RUN_AS_NODE;
  const electron = await _electron.launch({ executablePath: appRequire('electron'), args: [path.join(__dirname, 'blank-main.cjs'), '--disable-gpu', '--force-device-scale-factor=1'], env });
  try {
    const url = pathToFileURL(buildGallery()).href;
    const opened = electron.waitForEvent('window');
    await electron.evaluate(({ BrowserWindow }, url) => new BrowserWindow({ show: true, x: -4000, y: -4000, width: 1440, height: 900 }).loadURL(url), url);
    const page = await opened;
    await page.setViewportSize({ width: 1440, height: 900 });
    await page.getByRole('heading', { name: 'Components' }).waitFor();

    // Switch: Space toggles, and the state is announced.
    const on = page.getByRole('switch', { name: 'Notify me' });
    await on.focus();
    await page.keyboard.press('Space');
    assert.equal(await on.getAttribute('aria-checked'), 'false');
    await page.keyboard.press('Enter');
    assert.equal(await on.getAttribute('aria-checked'), 'true');

    // Segmented: arrow keys select and move focus.
    const layout = page.getByRole('group', { name: 'Layout' });
    await layout.getByRole('button', { name: 'Workbench' }).focus();
    await page.keyboard.press('ArrowRight');
    assert.equal(await layout.getByRole('button', { name: 'Native' }).getAttribute('aria-pressed'), 'true');
    assert.equal(await page.evaluate(() => document.activeElement.textContent), 'Native');
    await page.keyboard.press('ArrowRight');
    assert.equal(await layout.getByRole('button', { name: 'Workbench' }).getAttribute('aria-pressed'), 'true', 'wraps around');

    // Tabs: one tab stop, arrows and Home/End move the selection.
    const tabs = page.getByRole('tablist', { name: 'Run views' });
    assert.equal(await tabs.locator('[tabindex="0"]').count(), 1);
    await tabs.getByRole('tab', { name: 'Crew' }).focus();
    await page.keyboard.press('ArrowRight');
    assert.equal(await tabs.getByRole('tab', { name: /Changes/ }).getAttribute('aria-selected'), 'true');
    await page.keyboard.press('End');
    assert.equal(await tabs.getByRole('tab', { name: 'Trace' }).getAttribute('aria-selected'), 'true');
    await page.keyboard.press('Home');
    assert.equal(await tabs.getByRole('tab', { name: 'Crew' }).getAttribute('aria-selected'), 'true');

    // Composer: Send is off while empty; Enter sends, Shift+Enter adds a line.
    const box = page.getByRole('textbox', { name: 'Message the crew' });
    const send = page.getByRole('button', { name: 'Send' });
    assert.equal(await send.isDisabled(), true);
    await box.fill('Check the second receipt');
    assert.equal(await send.isDisabled(), false);
    await box.press('Shift+Enter');
    assert.match(await box.inputValue(), /\n$/);
    await box.press('Enter');
    assert.equal(await page.getByTestId('gallery-log').textContent(), 'Sent: Check the second receipt');
    assert.equal(await box.inputValue(), '');

    // Approval card: Tab reaches Approve first; Ctrl+Enter approves from inside the card.
    const card = page.getByRole('region', { name: 'Approval needed' });
    await card.getByRole('button', { name: 'Review changes' }).focus();
    await page.keyboard.press('Shift+Tab');
    assert.match(await page.evaluate(() => document.activeElement.textContent), /^Approve/);
    await page.keyboard.press('Control+Enter');
    assert.equal(await page.getByTestId('gallery-log').textContent(), 'Approved');
    await card.getByRole('button', { name: 'Reject' }).press('Enter');
    assert.equal(await page.getByTestId('gallery-log').textContent(), 'Rejected');

    // Focus rings: buttons draw their own; the search field and the composer draw one around themselves.
    await card.getByRole('button', { name: 'Review changes' }).focus();
    await page.keyboard.press('Tab');
    assert.equal(await page.evaluate(() => getComputedStyle(document.activeElement).outlineStyle), 'solid', 'Reject');
    await page.getByRole('textbox', { name: 'Filter runs' }).focus();
    assert.equal(await page.locator('.rc-field').evaluate(el => getComputedStyle(el).outlineStyle), 'solid', 'search field');
    await box.focus();
    assert.equal(await page.locator('.rc-composer').evaluate(el => getComputedStyle(el).outlineStyle), 'solid', 'composer');

    // Names: shortcut keys are not read as part of a button's name, and the composer chips say what they change.
    assert.equal(await card.getByRole('button', { name: 'Approve', exact: true }).count(), 1);
    await page.getByRole('button', { name: 'Model qwen3:8b. Change model' }).click();
    assert.equal(await page.getByTestId('gallery-log').textContent(), 'Model');

    // Holding Ctrl+Enter approves once.
    const before = Number(await page.getByTestId('gallery-approvals').textContent());
    await card.getByRole('button', { name: 'Review changes' }).focus();
    await page.keyboard.down('Control');
    for (let i = 0; i < 3; i++) await page.keyboard.down('Enter');
    await page.keyboard.up('Enter');
    await page.keyboard.up('Control');
    assert.equal(Number(await page.getByTestId('gallery-approvals').textContent()), before + 1);
  } finally { await electron.close(); }
});
