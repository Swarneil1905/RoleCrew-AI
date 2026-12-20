// Manual: node tests/desktop/readme-captures.cjs. Writes the README screenshots from the showcase fixture to docs/assets/screens.
const { mkdir } = require('node:fs/promises');
const path = require('node:path');
const { createRequire } = require('node:module');
const appDir = path.resolve(__dirname, '../../src/app');
const { _electron } = createRequire(path.join(appDir, 'package.json'))('playwright-core');
const output = path.resolve(__dirname, '../../docs/assets/screens');

async function main() {
  const env = {...process.env};
  delete env.ELECTRON_RUN_AS_NODE;
  const desktop = await _electron.launch({args: [appDir, '--fixture', 'showcase', '--disable-gpu', '--force-device-scale-factor=1'], env});
  try {
    const page = await desktop.firstWindow();
    // Off screen, so the run does not flash over the owner's work.
    await desktop.evaluate(({BrowserWindow}) => BrowserWindow.getAllWindows().forEach(w => w.setPosition(-4000, -4000)));
    page.setDefaultTimeout(60000);
    await mkdir(output, {recursive: true});
    await page.setViewportSize({width: 1440, height: 900});
    const nav = async name => {
      if (name !== 'Agents') return page.locator('nav').getByRole('button', {name, exact: true}).click();
      await page.keyboard.press('Control+K'); // Agents is a palette command in v0.3 (RD-04)
      await page.getByRole('combobox', {name: 'Search runs, crews and commands'}).fill('Go to Agents');
      await page.getByRole('option', {name: /^Go to Agents/}).first().click();
    };
    const shot = async name => {
      await page.evaluate(() => document.fonts.ready);
      await page.screenshot({path: path.join(output, name + '.png'), animations: 'disabled', scale: 'css'});
      console.log('wrote', name);
    };
    await page.locator('.status-bar > [data-status=health]:not([data-health=loading])', {hasText: 'Core connected'}).waitFor();
    const layout = async (name, dark) => {
      await nav('Settings');
      await page.getByRole('button', {name: 'Appearance', exact: true}).click();
      const switcher = page.locator('.titlebar').getByRole('button', {name, exact: true});
      if (await switcher.count()) await switcher.click();
      await page.getByRole('radio', {name: dark ? 'Dark' : 'Light', exact: true}).click();
    };
    await layout('Workbench', true);
    await nav('Runs');
    await page.locator('.run-row').first().click();
    await page.locator('.approval-card.awaiting').waitFor();
    await page.locator('.thread-viewport').evaluate(view => { view.scrollTop = view.scrollHeight; });
    await shot('workbench');
    await page.keyboard.press('Control+Backslash');
    await page.locator('.run-panes.split').waitFor();
    await shot('workbench-split');
    await page.keyboard.press('Control+Backslash');
    await page.locator('.run-panes:not(.split)').waitFor();
    // A run that stopped at its round limit: the Stopped word, the reason and the next step.
    await page.locator('.run-row', {hasText: 'Draft the key rotation runbook.'}).click();
    await page.getByRole('status', {name: 'How this run ended'}).waitFor();
    await page.getByText('Rotation steps drafted').first().waitFor();
    await shot('workbench-stopped');
    await nav('Agents');
    await page.locator('.mission-card').first().waitFor();
    await shot('agents');
    await nav('Crews');
    await page.getByRole('button', {name: 'Test with fake agents'}).waitFor();
    await page.getByLabel('Saved crew').selectOption('bug-fix');
    await page.waitForFunction(() => document.querySelector('[aria-label="Crew name"]').value === 'bug-fix');
    await shot('crews');
    await nav('Models');
    await page.locator('[data-provider-row=ollama] .provider-status').waitFor();
    await shot('models');
    await nav('Runs');
    await page.getByRole('button', {name: /^[＋+\s]*New run$/}).first().click();
    await page.getByRole('radio', {name: /Analyst debate/}).waitFor();
    await shot('new-run');
    await layout('Native', false);
    await nav('Runs');
    await page.locator('.analyst-runs tbody button').filter({hasText: 'warehouse'}).first().click();
    await page.locator('.briefing-claim button').first().waitFor();
    await shot('native');
    await page.locator('.analyst-runs tbody button').filter({hasText: 'key rotation'}).first().click();
    await page.getByRole('status', {name: 'How this run ended'}).waitFor();
    await page.getByText('Rotation steps drafted').first().waitFor();
    await shot('native-stopped');
  } finally { await desktop.close(); }
}
main().catch(error => { console.error(error); process.exit(1); });
