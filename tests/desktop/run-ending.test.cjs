const { test } = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const { createRequire } = require('node:module');
const appDir = path.resolve(__dirname, '../../src/app');
const { _electron } = createRequire(path.join(appDir, 'package.json'))('playwright-core');

// The showcase fixture holds one finished run per ending; a round-limit run must say Stopped, why, and offer Run again.
test('a run stopped by its round limit says Stopped, gives the reason and offers Run again', async () => {
  const env = {...process.env};
  delete env.ELECTRON_RUN_AS_NODE;
  const desktop = await _electron.launch({args: [appDir, '--fixture', 'showcase', '--disable-gpu', '--force-device-scale-factor=1'], env});
  try {
    const page = await desktop.firstWindow();
    // Off screen, so the run does not flash over the owner's work.
    await desktop.evaluate(({BrowserWindow}) => BrowserWindow.getAllWindows().forEach(w => w.setPosition(-4000, -4000)));
    page.setDefaultTimeout(60000);
    await page.locator('.status-bar > [data-status=health]:not([data-health=loading])', {hasText: 'Core connected'}).waitFor();
    const row = page.locator('.run-row', {hasText: 'Draft the key rotation runbook.'});
    assert.match(await row.innerText(), /Stopped/);
    assert.equal(await row.getAttribute('title'), 'The huddle reached its limit of 1 round.');
    await row.click();
    const banner = page.getByRole('status', {name: 'How this run ended'});
    await banner.getByText('The huddle reached its limit of 1 round.').waitFor();
    // Plain Run again sits under the thread (UI-44), so the header does not repeat it; the banner adds the raised limit.
    assert.equal(await page.getByRole('region', {name: 'Run controls'}).getByRole('button', {name: 'Run again', exact: true}).count(), 0);
    await banner.getByRole('button', {name: 'Run again with more rounds'}).waitFor();
    // UI-44: the thread's message box gives way to Run again, which opens New run with the same goal.
    assert.equal(await page.locator('.composer textarea').count(), 0);
    const goal = (await page.locator('.run-frame-title h1').textContent()).trim();
    await page.getByRole('button', {name: 'Run again with this goal'}).click();
    assert.equal(await page.locator('.new-run textarea').inputValue(), goal);
  } finally { await desktop.close(); }
});
