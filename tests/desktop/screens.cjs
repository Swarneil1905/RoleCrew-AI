const assert = require('node:assert/strict');
const { test } = require('node:test');
const { mkdir, rm } = require('node:fs/promises');
const { tmpdir } = require('node:os');
const path = require('node:path');
const { createRequire } = require('node:module');
const appDir = path.resolve(__dirname, '../../src/app');
const appRequire = createRequire(path.join(appDir, 'package.json'));
const { _electron } = appRequire('playwright-core');
const output = path.resolve(__dirname, '../../artifacts/ui-screens');
const fixtures = ['empty-profile', 'bug-fix-waiting', 'analyst-debate-done', 'core-offline'];

for (const fixture of fixtures) {
  test('Capture ' + fixture, {timeout: 120000}, async () => {
    const env = {...process.env};
    delete env.ELECTRON_RUN_AS_NODE;
    const desktop = await _electron.launch({
      args: [appDir, '--fixture', fixture, '--disable-gpu','--force-device-scale-factor=1'], env,
    });
    let profile;
    try {
      const page = await desktop.firstWindow();
      profile = await desktop.evaluate(({app}) => app.getPath('userData'));
      assert.equal(path.dirname(profile).toLowerCase(), path.resolve(tmpdir()).toLowerCase());
      assert.match(path.basename(profile), /^rolecrew-ui-fixture-[a-zA-Z0-9]+$/);
      page.setDefaultTimeout(15000);
      const heading = name => page.getByRole('heading', {name, exact: true});
      const nav = name => page.locator('nav').getByRole('button', {name, exact:true}).click();
      await mkdir(output, {recursive:true});
      for (const layout of ['workbench', 'native']) {
        await nav('Settings');
        const theme = page.getByRole('combobox', {name:/^(Theme|Appearance)/});
        const layoutSwitch = page.locator('.titlebar').getByRole('button', {name:layout === 'native' ? 'Native' : 'Workbench', exact:true});
        if (await layoutSwitch.count()) await layoutSwitch.click();
        await theme.selectOption(layout === 'native' ? 'light' : 'dark');
        await page.locator(layout === 'native' ? '.workbench.analyst' : '.workbench:not(.analyst)').waitFor();
        for (const [width,height] of [[1280,800],[1920,1080]]) {
          await page.setViewportSize({width,height});
          async function capture(name) {
            await page.evaluate(() => document.fonts.ready);
            const file = path.join(output, [fixture,layout,width+'x'+height,name].join('_')+'.png');
            const image = await page.screenshot({path:file,animations:'disabled',scale:'css'});
            assert.equal(image.readUInt32BE(16),width);
            assert.equal(image.readUInt32BE(20),height);
          }
          if (fixture === 'empty-profile') await page.reload();
          await nav('Runs');
          if (fixture === 'core-offline') {
            await page.getByText(/Couldn’t (load|refresh) runs/).first().waitFor();
            await capture('offline');
            continue;
          }
          await page.getByRole('button',{name:'Core connected',exact:true}).waitFor();
          if (fixture === 'empty-profile') {
            await page.getByText(/No runs yet/).first().waitFor();
            if (layout === 'native') {
              await capture('runs');
              await page.getByRole('button',{name:'New run',exact:true}).click();
            }
            await page.getByRole('button',{name:'Analyst debate',exact:true}).waitFor();
            await capture('new-run');
            await nav('Crews');
            await page.getByRole('button',{name:'Test with fake agents'}).waitFor();
            await page.getByLabel('Saved crew').selectOption('analyst-debate');
            await page.waitForFunction(() => document.querySelector('[aria-label="Crew name"]').value === 'analyst-debate');
            await capture('crew-setup');
            await nav('Connections');
            await heading('Connections').waitFor();
            await capture('connections');
            await nav('Settings');
            await heading('Settings').waitFor();
            await capture('settings');
            continue;
          }
          const row = layout === 'native' ? page.locator('.analyst-runs tbody button') : page.locator('.run-row');
          await row.first().click();
          if (fixture === 'analyst-debate-done') {
            await page.locator('.briefing-claim button').filter({hasText:'South!B2'}).first().click();
            await page.locator('.briefing aside details[open]').getByText('South!B2 = 9 returns from 90 orders').waitFor();
            await capture('briefing');
            continue;
          }
          await page.locator('.approval-card.awaiting').waitFor();
          await page.locator('.run-inspector').waitFor();
          await capture('thread-and-inspector');
          await page.locator('.approval-card.awaiting [data-packet]').click();
          await page.getByRole('dialog').waitFor();
          await capture('dispatch-packet');
          await page.getByRole('dialog').getByRole('button', {name:'Close',exact:true}).click();
          await page.getByRole('button',{name:/^Changes · 1$/}).click();
          await page.locator('.diff-review [role=status]').filter({hasText:'src/Returns.cs'}).waitFor();
          await page.getByText('return shipped - returned;', {exact:false}).first().waitFor();
          await capture('pending-diff');
          await page.getByRole('button',{name:'Close file changes'}).click();
          for (const name of ['Checks','Events','Output','Trace']) {
            await page.getByRole('tab',{name,exact:true}).click();
            await capture('panel-'+name.toLowerCase());
          }
        }
      }
    } finally {
      await desktop.close();
      if (profile && path.dirname(profile).toLowerCase() === path.resolve(tmpdir()).toLowerCase()
          && /^rolecrew-ui-fixture-[a-zA-Z0-9]+$/.test(path.basename(profile))) {
        await rm(profile, {recursive:true,force:true,maxRetries:10,retryDelay:100});
      }
    }
  });
}
