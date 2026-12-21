// How to put the app in the state each v0.3 target shows (RD-01).
// A screen issue adds its entry here, then sets "done": true for it in docs/design/mockups/v0.3/screens.json.
// From then on CI fails when the app drifts from that target.
//
// Entry shape: name: { fixture: 'fixture-name', open: async page => { ...clicks that reach the state... } }
const { pathToFileURL } = require('node:url');
const { buildGallery } = require('./build-gallery.cjs');
const assert = require('node:assert/strict');

const sampleGoal = 'Find why the March returns report double counts refunds, and fix it with a test.';
function launchScreen(home) {
  return { fixture: 'mockup-v03', clock: '2026-11-28T06:02:30Z', timezone: 'UTC', open: async (page, desktop) => {
    // The New run board shows the owner's Every call preference. Home uses the default.
    if (!home) {
      await page.evaluate(() => localStorage.setItem('rolecrew.settings.v1', JSON.stringify({ version: 1, modelApproval: 'everyCall' })));
      await page.reload();
      await page.locator('.status-bar > [data-status=health]:not([data-health=loading])').waitFor();
    }
    const profile = await desktop.evaluate(({ app }) => app.getPath('userData'));
    const folder = require('node:path').join(profile, 'returns-service');
    await page.evaluate(path => localStorage.setItem('rolecrew.workspaces.recent.v1', JSON.stringify([path])), folder);
    await page.locator('nav [data-section=home]').click();
    if (!home) await page.keyboard.press('Control+n');
    const form = page.locator(home ? '.launch-home' : '.launch-form');
    await form.getByRole('button', { name: /Workspace/ }).click();
    await page.getByRole('radio', { name: /returns-service/ }).click();
    await page.getByRole('button', { name: 'Close workspace' }).click();
    await form.getByRole('button', { name: /Model/ }).click();
    await page.getByRole('button', { name: 'Use lead model for everyone' }).waitFor();
    const picker = page.getByRole('dialog').getByRole('combobox').first();
    await picker.click();
    const options = page.getByRole('listbox');
    await options.getByRole('option', { name: /qwen3:8b/ }).waitFor();
    assert.equal(await options.getByRole('option', { name: /nomic-embed-text|qwen2.5:1.5b/ }).count(), 0);
    await picker.press('Escape');
    await page.getByRole('button', { name: 'Use lead model for everyone' }).click();
    await page.getByRole('button', { name: 'Close models' }).click();
    assert.deepEqual(await form.getByRole('alert').allTextContents(), []);
    await form.getByLabel('Goal', { exact: true }).fill(sampleGoal);
    if (home) {
      await form.getByText('6 models', { exact: true }).waitFor();
      await form.getByText('Unknown', { exact: true }).waitFor();
    } else {
      const count = () => page.evaluate(async () => (await window.rolecrew.request('runs.list', {})).runs.length);
      const before = await count();
      await form.getByText('Preview what will be sent').click();
      await page.getByRole('dialog').getByText(sampleGoal, { exact: true }).waitFor();
      await page.keyboard.press('Escape');
      assert.equal(await count(), before);
      await form.getByText('Ready to start').waitFor();
    }
    await page.mouse.move(0, 0);
  }, verify: async page => {
    if (home) {
      await page.getByRole('button', { name: 'Debate a decision' }).click();
      assert.equal(await page.locator('.launch-home textarea').inputValue(), 'Debate a decision');
      return;
    }
    const form = page.locator('.launch-form');
    await form.getByRole('radio', { name: 'Single agent' }).click();
    await form.getByRole('button', { name: /Workspace/ }).click();
    await page.getByText('Use no folder for a text-only goal').click();
    const goal = form.getByLabel('Goal', { exact: true });
    await goal.fill('');
    await goal.press('Control+Enter');
    await form.getByText('Enter a goal.').waitFor();
    await goal.fill('Describe what a refund means.');
    await form.getByText('Ready to start').waitFor();
    await goal.press('Control+Enter');
    await page.waitForFunction(async () => (await window.rolecrew.request('runs.list', {})).runs
      .some(run => run.goal === 'Describe what a refund means.' && run.workspace === 'rolecrew:text-only'), null, { timeout: 10000 });
  } };
}

const screens = {
  '06-models': { fixture: 'mockup-v03', open: async page => {
    await page.locator('nav [data-section=connections]').click();
    await page.getByText('15.7 GB').waitFor();
    await page.getByText('Embeddings only').waitFor();
    await page.mouse.move(0, 0);
  }, verify: async page => {
    const table = page.getByRole('table', { name: 'Installed' });
    const switches = table.getByRole('switch');
    const button = name => page.getByRole('button', { name, exact: true });
    assert.equal(await switches.count(), 5);
    await button('Tools').press('Enter');
    assert.equal(await switches.count(), 4);
    await button('Vision').press('Space');
    assert.equal(await switches.count(), 2);
    await button('All').click();
    await page.getByLabel('Search models').fill('nomic');
    assert.equal(await switches.count(), 0);
    await table.getByText('Embeddings only').waitFor();
    await page.getByLabel('Search models').fill('');
    const small = table.getByRole('switch', { name: /qwen2.5/ });
    assert.equal(await small.isChecked(), false);
    await small.press('Space');
    await table.locator('[role=switch][aria-checked=true][aria-label*="qwen2.5"]').waitFor();
    await button('Test again').press('Enter');
    await button('Test again').waitFor();
    assert.equal(await small.isChecked(), true);
    await button('Download a model').press('Enter');
    await page.locator('.download-form').waitFor();
    await page.locator('.titlebar').getByRole('button', { name: 'Native', exact: true }).click();
    await page.locator('nav [data-section=connections]').click();
    await page.locator('[data-provider-row=ollama]').click();
    const navigation = page.locator('.nav-toggle');
    if (await navigation.getAttribute('aria-expanded') === 'false') await navigation.click();
    await page.setViewportSize({ width: 853, height: 533 });
    await table.waitFor();
    assert.ok((await page.locator('.catalog-content').boundingBox()).width > 460, 'Native detail remains usable at 150% with navigation open');
  } },
  '07-settings': { fixture: 'mockup-v03', open: async page => {
    await page.evaluate(() => localStorage.setItem('rolecrew.settings.v1', JSON.stringify({ version: 1, defaultWorkspace: '~/rolecrew-ui-test' })));
    await page.reload();
    await page.locator('nav [data-section=settings]').click();
    await page.getByRole('button', { name: 'Cloud only' }).waitFor();
    await page.locator('.status-bar > [data-status=health]:not([data-health=loading])').waitFor();
    await page.mouse.move(0, 0);
  }, verify: async page => {
    const policy = name => page.getByRole('button', { name, exact: true });
    const stop = page.getByRole('switch', { name: 'Confirm before stopping a run' });
    assert.equal(await policy('Cloud only').getAttribute('aria-pressed'), 'true');
    await policy('Cloud only').press('ArrowRight');
    assert.equal(await policy('Never').getAttribute('aria-pressed'), 'true');
    await policy('Every call').click();
    await stop.press('Space');
    await page.getByRole('radio', { name: 'Dark' }).press('ArrowRight');
    await page.locator('html[data-theme=light]').waitFor();
    await page.reload();
    await page.locator('nav [data-section=settings]').click();
    assert.equal(await policy('Every call').getAttribute('aria-pressed'), 'true');
    assert.equal(await stop.isChecked(), false);
    assert.equal(await page.getByRole('radio', { name: 'Light' }).isChecked(), true);
  } },
  '02-home': launchScreen(true),
  '03-new-run': launchScreen(false),
  '04-review': { fixture: 'mockup-v03', clock: '2026-11-28T06:02:30Z', timezone: 'UTC', open: async page => {
    await page.locator('nav [data-section=review]').click();
    await page.locator('.review-detail code').getByText(/receipt.RefundedUnits/).waitFor();
    await page.mouse.move(0, 0);
  }, verify: async page => {
    const detail = page.locator('.review-detail');
    assert.equal(await detail.getByRole('switch').count(), 0);
    await page.getByRole('button', { name: 'Waiting', exact: true }).press('Control+Enter');
    await detail.getByRole('button', { name: 'Side by side' }).click();
    await detail.locator('.rc-patch-split').waitFor();
    await detail.getByRole('button', { name: 'Unified' }).click();
    const id = await page.locator('.review-list li').getAttribute('data-approval-id');
    await page.keyboard.press('Control+Enter');
    await page.waitForFunction(async key => !(await window.rolecrew.request('approvals.list', {})).approvals
      .some(item => item.approvalId === key), id, { timeout: 10000 });
    await page.getByRole('button', { name: 'Decided', exact: true }).click();
    await page.locator('.review-list li').first().waitFor();
    assert.equal(await page.locator('.review-list li').first().getAttribute('data-approval-id'), id);
    await detail.getByText('Approved', { exact: true }).waitFor();
    assert.equal(await detail.locator('[data-approve]').count(), 0);
  } },
  '05-crews': { fixture: 'mockup-v03', open: async page => {
    const health = page.locator('.status-bar > [data-status=health]');
    assert.match(await health.innerText(), /Ollama · 6 models/);
    await page.locator('nav [data-section=crews]').click();
    await page.mouse.move(0, 0);
    const key = name => page.getByRole('button', { name, exact: true }).press('Enter');
    const details = page.getByRole('complementary', { name: 'Agent details' });
    await key('Inspect patch-reviewer');
    await details.getByText('Reviewer', { exact: true }).waitFor();
    assert.equal(await details.getByRole('switch', { name: 'Write files' }).isChecked(), false);
    await key('Inspect patch-author');
    assert.equal(await details.getByRole('switch', { name: 'Write files' }).isChecked(), true);
    const write = details.getByRole('switch', { name: 'Write files' });
    await write.press('Space');
    assert.equal(await write.isChecked(), false);
    await key('Reset draft');
    await page.getByRole('group', { name: 'Unsaved changes' }).waitFor();
    assert.equal(await details.evaluate(element => element.inert), true);
    assert.equal(await page.locator('.board-center header').evaluate(element => element.inert), true);
    await key('Discard edits');
    await page.locator('.crew-details:not([inert])').waitFor();
    assert.equal(await write.isChecked(), true);
    await key('Play');
    await key('Pause');
    const step = page.locator('[aria-current=step]');
    assert.equal(await step.innerText(), 'Setup');
    await key('Play');
    await page.locator('[aria-current=step]', { hasText: 'Lead' }).waitFor();
    await key('Restart');
    await page.locator('[aria-current=step]', { hasText: 'Setup' }).waitFor();
    await page.locator('[aria-current=step]', { hasText: 'Challenger' }).waitFor();
    const flow = page.locator('.crew-board .rc-wire--flow');
    const motion = () => flow.evaluate(el => getComputedStyle(el).animationName);
    await page.emulateMedia({ reducedMotion: 'no-preference' });
    assert.equal(await motion(), 'rc-flow');
    await key('Pause motion');
    assert.equal(await motion(), 'none');
    await key('Play motion');
    await page.emulateMedia({ reducedMotion: 'reduce' });
    assert.equal(await motion(), 'none');
  } },
  '01-run-stage': { fixture: 'mockup-v03', clock: '2026-11-28T06:02:30Z', timezone: 'UTC',
    open: async page => {
      await page.locator('.run-row', { hasText: 'Q3 donor retention brief' }).click();
      const spinner = page.locator('.run-graph .rc-spinner');
      await spinner.waitFor();
      const toolbar = page.getByRole('toolbar', { name: 'Canvas' });
      const motion = locator => locator.evaluate(el => getComputedStyle(el).animationName);
      await page.emulateMedia({ reducedMotion: 'no-preference' });
      assert.equal(await motion(spinner), 'rc-spin');
      await toolbar.getByText('Pause motion').press('Enter');
      assert.equal(await motion(spinner), 'none');
      await toolbar.getByText('Play motion').press('Enter');
      await page.emulateMedia({ reducedMotion: 'reduce' });
      assert.equal(await motion(spinner), 'none');
      await page.locator('.run-card').click();
      const graph = page.getByRole('img', { name: /patch-author.*Waiting for you/ });
      await graph.waitFor();
      await page.locator('.run-activity .rc-step-badge').waitFor();
      assert.equal(await graph.getAttribute('aria-live'), 'polite');
      const flow = graph.locator('.rc-wire--flow');
      assert.equal(await flow.count(), 1);
      const animation = () => motion(flow);
      await page.emulateMedia({ reducedMotion: 'no-preference' });
      assert.equal(await animation(), 'rc-flow');
      const size = async () => (await graph.boundingBox()).width;
      const fitted = await size();
      await toolbar.getByRole('button', { name: 'Zoom in' }).press('Enter');
      assert.ok(await size() > fitted);
      await toolbar.getByRole('button', { name: 'Fit' }).press('Enter');
      assert.equal(await size(), fitted);
      await toolbar.getByRole('button', { name: 'Zoom out' }).press('Enter');
      assert.ok(await size() < fitted);
      await toolbar.getByRole('button', { name: 'Fit' }).press('Enter');
      assert.equal(await size(), fitted);
      await toolbar.getByText('Pause motion').press('Enter');
      assert.equal(await animation(), 'none');
      await page.locator('#Run-ledger').click();
      await page.locator('.ledger-tab').waitFor();
      await page.locator('#Run-thread').click();
      await graph.waitFor();
      assert.equal(await animation(), 'none', 'returning to Crew respects Pause motion');
      await toolbar.getByText('Play motion').press('Enter');
      assert.equal(await animation(), 'rc-flow');
      await page.emulateMedia({ reducedMotion: 'reduce' });
      assert.equal(await animation(), 'none');
      const before = await graph.screenshot();
      await page.waitForTimeout(200);
      assert.ok(before.equals(await graph.screenshot()), 'reduced motion keeps the stage still');
    } },
  // RD-03: the component gallery, opened in the app window.
  // RD-04: the title bar and rail, with the waiting run open so Runs is selected and Review shows its badge.
  '01-run-shell': { fixture: 'bug-fix-waiting', open: async page => { await page.locator('.run-row').first().click(); await page.locator('.approval-card.awaiting').waitFor(); } },
  // RD-05 part 1: the runs list, read half a minute after UiFixture.V03Now (06:02 UTC), so a run started at 06:00 reads 2m.
  '01-run-list': { fixture: 'mockup-v03', clock: '2026-11-28T06:02:30Z',
    open: async page => { await page.locator('.run-card').click(); await page.locator('.approval-card.awaiting').waitFor(); } },
  // RD-05 part 2: the run header and tabs, read at the same moment and in UTC, so "started 06:00" matches the canvas.
  '01-run-header': { fixture: 'mockup-v03', clock: '2026-11-28T06:02:30Z', timezone: 'UTC',
    open: async page => { await page.locator('.run-card').click(); await page.locator('.run-frame-title h1').waitFor(); } },
  // RD-05 part 3a: the conversation down to the approval card, read at the same moment and in UTC for the message times.
  '01-run-conversation': { fixture: 'mockup-v03', clock: '2026-11-28T06:02:30Z', timezone: 'UTC',
    open: async page => { await page.locator('.run-card').click(); await page.locator('.run-conversation .rc-expand').waitFor(); } },
  '00-components': { fixture: 'empty-profile', open: page => page.goto(pathToFileURL(buildGallery()).href).then(() => page.getByRole('heading', { name: 'Components' }).waitFor()) },
};

module.exports = { screens };
