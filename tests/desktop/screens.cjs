const assert = require('node:assert/strict');
const { test } = require('node:test');
const { mkdir, readFile, stat, writeFile } = require('node:fs/promises');
const { setTimeout: delay } = require('node:timers/promises');
const { tmpdir } = require('node:os');
const path = require('node:path');
const { createRequire } = require('node:module');
const appDir = path.resolve(__dirname, '../../src/app');
const appRequire = createRequire(path.join(appDir, 'package.json'));
const { _electron } = appRequire('playwright-core');
const axeSource = require('node:fs').readFileSync(appRequire.resolve('axe-core/axe.min.js'), 'utf8');
const output = path.resolve(__dirname, '../../artifacts/ui-screens');
const fixtures = ['empty-profile', 'bug-fix-waiting', 'analyst-debate-done', 'core-offline', 'showcase'];

async function checkProfileRemoved(profile) {
  for (let attempt = 0; attempt < 100; attempt++) {
    if (!await stat(profile).catch(error => { if (error.code !== 'ENOENT') throw error; })) return;
    await delay(100);
  }
  assert.fail('Fixture profile remained after Electron exited: ' + profile);
}

// Serious and critical axe results for every captured screen, written to axe.json at the end.
const axeReport = [];

async function axeCheck(page, label) {
  if (await page.evaluate(() => typeof axe === 'undefined')) await page.evaluate(axeSource);
  const result = await page.evaluate(() => axe.run(document, {runOnly: ['wcag2a', 'wcag2aa', 'wcag21aa']}));
  const bad = result.violations.filter(v => v.impact === 'serious' || v.impact === 'critical');
  axeReport.push({screen: label, checked: result.passes.length + result.violations.length,
    violations: bad.map(v => ({id: v.id, impact: v.impact, nodes: v.nodes.slice(0, 3).map(n => n.target.join(' '))}))});
  return bad;
}

async function launch(fixture) {
  const env = {...process.env};
  delete env.ELECTRON_RUN_AS_NODE;
  return _electron.launch({args: [appDir, '--fixture', fixture, '--disable-gpu','--force-device-scale-factor=1'], env});
}

async function settleThread(page) {
  await page.locator('.thread-viewport').evaluate(view => { view.scrollTop = view.scrollHeight; });
  await page.waitForFunction(async () => {
    const viewport = document.querySelector('.thread-viewport');
    const approval = viewport?.querySelector('.approval-card.awaiting');
    if (!approval || viewport.scrollHeight - viewport.scrollTop - viewport.clientHeight > 1) return false;
    const bounds = () => [...viewport.querySelectorAll('.thread-row')].map(row => {
      const {top,bottom} = row.getBoundingClientRect();
      return [top,bottom];
    });
    const first = bounds();
    await new Promise(requestAnimationFrame);
    await new Promise(requestAnimationFrame);
    const second = bounds();
    if (first.length !== second.length || second.length === 0) return false;
    return second.every(([top,bottom],i) => Math.abs(top-first[i][0]) < 0.5 && Math.abs(bottom-first[i][1]) < 0.5 &&
      (i === 0 || top >= second[i-1][1] - 1));
  });
}

// A run tab fills its area down to the bottom edge, and only one region inside it scrolls (UI-38).
// Every open pane is checked, so split view counts too. Layout is read until it settles after a resize or tab switch.
async function assertFills(page, label) {
  let result;
  for (let i = 0; i < 20; i++) {
    result = await page.evaluate(() => [...document.querySelectorAll('.run-pane')].filter(pane => pane.offsetParent).map(pane => {
      const area = pane.closest('.editor-main').getBoundingClientRect();
      const scrolls = el => /(auto|scroll)/.test(getComputedStyle(el).overflowY) && el.scrollHeight > el.clientHeight + 1;
      return {gap: Math.round(area.bottom - pane.getBoundingClientRect().bottom),
        scrollers: [pane, ...pane.querySelectorAll('*')].filter(scrolls).map(el => el.className)};
    }));
    if (result.length && result.every(pane => pane.gap <= 1 && pane.scrollers.length <= 1)) return;
    await page.waitForTimeout(100);
  }
  assert.ok(result.length, label + ': no run pane is open');
  for (const {gap, scrollers} of result) {
    assert.ok(gap <= 1, label + ': the tab stops ' + gap + 'px above the bottom of its area');
    assert.ok(scrollers.length <= 1, label + ': more than one region scrolls: ' + scrollers.join(', '));
  }
}

// The span header fits its row (in the narrow Native pane it ran under the details), and the details sit beside or below the table.
async function assertInspectorClear(page, label) {
  const overlap = await page.evaluate(() => {
    const head = document.querySelector('.span-head'), details = document.querySelector('.span-details').getBoundingClientRect();
    const table = document.querySelector('.span-table').getBoundingClientRect();
    return head.scrollWidth > head.clientWidth + 1 || (table.right > details.left + 1 && table.bottom > details.top + 1);
  });
  assert.equal(overlap, false, label + ': the span details overlap the span table');
}

async function recordedState(fixture) {
  const app = await launch(fixture);
  try {
    const page = await app.firstWindow();
    await page.locator('.run-row').first().waitFor();
    const {run,trace,artifactId} = await page.evaluate(async () => {
      const request = window.rolecrew.request;
      const {runs:[run]} = await request('runs.list', {});
      const trace = await request('inspector.spans', {runId:run.runId});
      const {artifactId} = await request('runs.export', {runId:run.runId});
      return {run,trace,artifactId};
    });
    return {run,trace,transcript:JSON.parse(await readFile(artifactId,'utf8'))};
  } finally { await app.close(); }
}

test('fresh scripted profiles produce identical run summaries, transcripts and timelines', {timeout:120000}, async () => {
  for (const name of ['bug-fix-waiting','analyst-debate-done'])
    assert.deepEqual(await recordedState(name), await recordedState(name), name);
});

for (const fixture of fixtures) {
  test('Capture ' + fixture, {timeout: 240000}, async () => {
    const desktop = await launch(fixture);
    let profile;
    try {
      const page = await desktop.firstWindow();
      // Park the window off screen so the run does not flash over the owner's work.
      await desktop.evaluate(({BrowserWindow}) => BrowserWindow.getAllWindows().forEach(w => { w.setPosition(-4000, -4000); }));
      profile = await desktop.evaluate(({app}) => app.getPath('userData'));
      assert.equal(path.dirname(profile).toLowerCase(), path.resolve(tmpdir()).toLowerCase());
      assert.match(path.basename(profile), /^rolecrew-ui-fixture-[a-zA-Z0-9]+$/);
      page.setDefaultTimeout(15000);
      const heading = name => page.getByRole('heading', {name, exact: true});
      const nav = async name => {
        if (name !== 'Agents') return page.locator('nav').getByRole('button', {name, exact:true}).click();
        await page.keyboard.press('Control+K'); // Agents is a palette command in v0.3 (RD-04)
        await page.getByRole('combobox', {name:'Search runs, crews and commands'}).fill('Go to Agents');
        await page.getByRole('option', {name:/^Go to Agents/}).first().click();
      };
      await mkdir(output, {recursive:true});
      for (const layout of ['workbench', 'native']) {
        await nav('Settings');
        await page.getByRole('button', {name:'Appearance', exact:true}).click();
        const layoutSwitch = page.locator('.titlebar').getByRole('button', {name:layout === 'native' ? 'Native' : 'Workbench', exact:true});
        if (await layoutSwitch.count()) await layoutSwitch.click();
        await page.getByRole('radio', {name:layout === 'native' ? 'Light' : 'Dark', exact:true}).click();
        await page.locator(layout === 'native' ? '.workbench.analyst' : '.workbench:not(.analyst)').waitFor();
        for (const [width,height] of [[1280,800],[1440,900],[1920,1080]]) {
          await page.setViewportSize({width,height});
          async function capture(name) {
            await page.evaluate(() => document.fonts.ready);
            if (await page.locator('.run-inspector').isVisible())
              await page.locator('.run-inspector .span-list [role=treeitem]').first().waitFor();
            if (await page.locator('.thread-viewport .approval-card.awaiting').isVisible()) await settleThread(page);
            const file = path.join(output, [fixture,layout,width+'x'+height,name].join('_')+'.png');
            const image = await page.screenshot({path:file,animations:'disabled',scale:'css'});
            assert.equal(image.readUInt32BE(16),width);
            assert.equal(image.readUInt32BE(20),height);
            await axeCheck(page, [fixture,layout,width+'x'+height,name].join('_'));
          }
          if (fixture === 'empty-profile') await page.reload();
          await nav('Runs');
          if (fixture === 'core-offline') {
            await page.getByText(/Couldn’t (load|refresh) runs/).first().waitFor();
            await capture('offline');
            continue;
          }
          // The status bar has the core connected and its connection health settled.
          // The showcase seeds eight runs before the core is ready, so it gets longer than the default wait.
          await page.locator('.status-bar > [data-status=health]:not([data-health=loading])', {hasText:'Core connected'}).waitFor(fixture === 'showcase' ? {timeout:60000} : {});
          if (fixture === 'empty-profile') {
            await page.getByText(/No runs yet/).first().waitFor();
            await capture('runs');
            await page.getByRole('button',{name:/^[＋+\s]*New run$/}).first().click();
            await page.getByRole('radio',{name:/Analyst debate/}).waitFor();
            await capture('new-run');
            await nav('Crews');
            await page.getByRole('button',{name:'Test with fake agents'}).waitFor();
            await page.getByLabel('Saved crew').selectOption('analyst-debate');
            await page.waitForFunction(() => document.querySelector('[aria-label="Crew name"]').value === 'analyst-debate');
            await capture('crew-setup');
            await nav('Agents');
            await page.locator('.mission').waitFor();
            await page.getByRole('button',{name:'Library',exact:true}).click();
            await page.locator('.agents-table tbody tr').first().waitFor();
            await capture('agents');
            await nav('Models');
            await heading('Models').waitFor();
            await page.locator('[data-provider-row=ollama] .provider-status').waitFor();
            await capture('connections');
            await nav('Settings');
            await heading('Settings').waitFor();
            await capture('settings');
            for (const category of ['Appearance', 'Runs and approvals', 'Privacy and data', 'Updates', 'Keyboard', 'About']) {
              await page.getByRole('button', {name:category, exact:true}).click();
              await capture('settings-' + category.toLowerCase().replace(/ /g, '-'));
            }
            continue;
          }
          const row = layout === 'native' ? page.locator('.analyst-runs tbody button') : page.locator('.run-row');
          if (fixture === 'showcase') {
            // A run stopped at its round limit: the Stopped word, the reason and the next step.
            await row.filter({hasText:'Draft the key rotation runbook.'}).first().click();
            await page.locator('.status-bar :text-is("Stopped"):visible').first().waitFor();
            await page.getByRole('status', {name:'How this run ended'}).getByText('The huddle reached its limit of 1 round.').waitFor();
            await page.getByText('Rotation steps drafted').first().waitFor();
            await capture('stopped');
            continue;
          }
          await row.first().click();
          if (fixture === 'analyst-debate-done') {
            await page.locator('.briefing-claim button').filter({hasText:'South!B2'}).first().click();
            await page.locator('.briefing aside details[open]').getByText('South!B2 = 9 returns from 90 orders').waitFor();
            await capture('briefing');
            continue;
          }
          // The fixture's pending write in the cross-run inbox, with the same approval card as the thread.
          await nav(/^Review, 1 waiting$/);
          await page.locator('.review-list .approval-card.awaiting').waitFor();
          await capture('review');
          await nav('Agents');
          await page.locator('.mission-card').first().waitFor();
          await capture('agents-live');
          await nav('Runs');
          await row.first().click();
          await page.locator('.approval-card.awaiting').waitFor();
          await capture('thread');
          // Open approval in the run header lands on the waiting approval's first usable button (UI-39).
          // Native keeps run actions in the run detail header (QA-12); Workbench in its run controls bar.
          await (layout === 'native' ? page.getByRole('region', {name: 'Run detail'}).locator('.run-heading')
            : page.getByRole('region', {name: 'Run controls'})).getByRole('button', {name: 'Open approval'}).click();
          await page.waitForFunction(native => document.activeElement?.closest(native ? '.analyst-message' : '.approval-card.awaiting'), layout === 'native');
          if (layout === 'workbench') {
            const ledgerToggle = page.getByRole('button',{name:'Show ledger beside thread',exact:true});
            if (await ledgerToggle.getAttribute('aria-pressed') === 'false') await ledgerToggle.click();
            await page.locator('.thread-with-ledger .run-ledger').waitFor();
            await capture('thread-with-ledger');
          }
          await page.keyboard.press('Control+K');
          await page.getByRole('combobox', {name:'Search runs, crews and commands'}).fill('re');
          await page.locator('.command-palette [role=status]').filter({hasText:/results?\./}).waitFor();
          await capture('command-palette');
          await page.keyboard.press('Escape');
          await page.locator('dialog[open]').waitFor({state:'detached'});
          // v0.3 has no menu bar (RD-04): the run commands are the palette's command list.
          await page.keyboard.press('Control+K');
          await page.getByRole('combobox', {name:'Search runs, crews and commands'}).fill('>run');
          await page.locator('.command-palette [role=status]').filter({hasText:/results?\./}).waitFor();
          await capture('palette-run-commands');
          await page.keyboard.press('Escape');
          await page.locator('dialog[open]').waitFor({state:'detached'});
          if (layout === 'workbench') {
            await page.locator('.run-row').first().focus();
            await page.keyboard.press('Shift+F10');
            await page.getByRole('menu', {name:/^Actions for /}).waitFor();
            await capture('sidebar-run-menu');
            await page.keyboard.press('Escape');
          }
          await page.locator('.approval-card.awaiting [data-packet]').click();
          await page.getByRole('dialog').waitFor();
          await capture('dispatch-packet');
          await page.getByRole('dialog').getByRole('button', {name:'Close',exact:true}).click();
          // A typed rejection note survives the visit to Diff; Show changes opens the revision the core says the approval cites.
          const draft = 'Keep the shipped total until returns post.';
          await page.locator('.approval-card.awaiting [data-reject]').click();
          await page.locator('.approval-card.awaiting textarea').fill(draft);
          await page.locator('.approval-card.awaiting [data-changes]').click();
          await page.locator('.diff-review [role=status]').filter({hasText:'src/Returns.cs'}).waitFor();
          await page.getByText('return shipped - returned;', {exact:false}).first().waitFor();
          await page.locator('.diff-file').filter({hasText:'tests/ReturnsTests.cs'}).filter({hasText:'Applied'}).waitFor();
          await capture('diff');
          await page.getByRole('button',{name:'Side by side',exact:true}).click();
          await page.locator('.diff-viewport[aria-label^="Side-by-side"]').waitFor();
          await capture('diff-side-by-side');
          await page.getByRole('button',{name:'Unified',exact:true}).click();
          await page.locator('#Run-thread').click();
          await page.locator('.approval-card.awaiting textarea').waitFor();
          if (await page.locator('.approval-card.awaiting textarea').inputValue() !== draft) throw new Error('The rejection draft was lost.');
          await capture('approval-draft');
          await page.locator('.approval-card.awaiting').getByRole('button',{name:'Cancel',exact:true}).click();
          if (layout === 'workbench') {
            await page.keyboard.press('Control+Backslash');
            await page.locator('.run-panes.split').waitFor();
            await page.locator('.approval-card.awaiting').waitFor();
            await capture('thread-diff-split');
            await page.keyboard.press('Control+Backslash');
            await page.locator('.run-panes:not(.split)').waitFor();
          }
          await page.locator('#Run-ledger').click();
          await page.locator('.run-pane .ledger-tab').waitFor();
          await capture('ledger');
          await assertFills(page, [layout, width + 'x' + height, 'ledger'].join(' '));
          await page.locator('#Run-inspector').click();
          await page.locator('.run-inspector .span-list [role=treeitem]').first().waitFor();
          await capture('inspector');
          await assertFills(page, [layout, width + 'x' + height, 'inspector'].join(' '));
          await assertInspectorClear(page, [layout, width + 'x' + height, 'inspector'].join(' '));
          await page.locator('#Run-thread').click();
          await page.locator('.approval-card.awaiting').waitFor();
          const panelReady = { Checks: '.run-checks li', Events: '.panel-event', Output: '.panel-host', Trace: '.panel-trace tbody tr' };
          // The native layout has no bottom panel.
          for (const name of layout === 'workbench' ? ['Checks','Events','Output','Trace'] : []) {
            await page.getByRole('tablist',{name:'Panel'}).getByRole('tab',{name,exact:true}).click();
            await page.locator('.bottom-panel ' + panelReady[name]).first().waitFor();
            await capture('panel-'+name.toLowerCase());
          }
        }
      }
      assert.deepEqual(axeReport.filter(r => r.violations.length), [], 'axe serious or critical violations');
    } finally {
      await writeFile(path.join(output, 'axe-' + fixture + '.json'), JSON.stringify(axeReport.splice(0), null, 1));
      await desktop.close();
      if (profile) await checkProfileRemoved(profile);
    }
  });
}

// Windows text scaling of 150% and 200% shrinks the layout viewport; browser zoom gives the same effective width.
test('Main flows hold at 150% and 200% text scaling', {timeout: 120000}, async () => {
  const desktop = await launch('bug-fix-waiting');
  let profile;
  try {
    const page = await desktop.firstWindow();
    await desktop.evaluate(({BrowserWindow}) => BrowserWindow.getAllWindows().forEach(w => w.setPosition(-4000, -4000)));
    profile = await desktop.evaluate(({app}) => app.getPath('userData'));
    page.setDefaultTimeout(15000);
    await mkdir(output, {recursive:true});
    await page.setViewportSize({width:1280,height:800});
    const nav = name => page.locator('nav [data-section=' + name.toLowerCase().replace('models', 'connections') + ']').click();
    await page.locator('.status-bar > [data-status=health]:not([data-health=loading])', {hasText:'Core connected'}).waitFor();
    for (const layout of ['workbench', 'native']) {
      await nav('Settings');
      await page.getByRole('button', {name:'Appearance', exact:true}).click();
      const layoutSwitch = page.locator('.titlebar').getByRole('button', {name:layout === 'native' ? 'Native' : 'Workbench', exact:true});
      if (await layoutSwitch.count()) await layoutSwitch.click();
      await page.locator(layout === 'native' ? '.workbench.analyst' : '.workbench:not(.analyst)').waitFor();
      for (const scale of [1.5, 2]) {
        await desktop.evaluate(({BrowserWindow}, zoom) => BrowserWindow.getAllWindows()[0].webContents.setZoomFactor(zoom), scale);
        for (const section of ['Runs', 'Review', 'Models', 'Settings']) {
          await nav(section);
          await page.evaluate(() => document.fonts.ready);
          const wide = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
          const over = wide > 1 ? await page.evaluate(() => [...document.querySelectorAll('body *')].filter(e => e.getBoundingClientRect().right > innerWidth + 1)
            .filter(e => { for (let p = e.parentElement; p && p !== document.body; p = p.parentElement) if (getComputedStyle(p).overflowX !== 'visible') return false; return true; })
            .sort((a, b) => b.getBoundingClientRect().right - a.getBoundingClientRect().right).slice(0, 6)
            .concat([...document.querySelectorAll('body *')].filter(e => Math.abs(e.getBoundingClientRect().right - document.documentElement.scrollWidth) < 3).slice(0, 6)
              .map(e => { e.dataset.probe = getComputedStyle(e).position; return e; })).map(e => e.tagName + '.' + (e.className?.baseVal ?? e.className) + ':' + Math.round(e.getBoundingClientRect().right) + (e.dataset.probe ? '/' + e.dataset.probe : '')).join(' ')) : '';
          assert.ok(wide <= 1, `${layout} ${section} at ${scale * 100}%: page scrolls sideways by ${wide}px ${over}`);
          await page.screenshot({path: path.join(output, `scale-${scale * 100}_${layout}_${section.toLowerCase()}.png`), animations:'disabled'});
        }
      }
      await desktop.evaluate(({BrowserWindow}) => BrowserWindow.getAllWindows()[0].webContents.setZoomFactor(1));
    }
  } finally {
    await desktop.close();
    if (profile) await checkProfileRemoved(profile);
  }
});
