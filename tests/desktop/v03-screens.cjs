// How to put the app in the state each v0.3 target shows (RD-01).
// A screen issue adds its entry here, then sets "done": true for it in docs/design/mockups/v0.3/screens.json.
// From then on CI fails when the app drifts from that target.
//
// Entry shape: name: { fixture: 'fixture-name', open: async page => { ...clicks that reach the state... } }
const { pathToFileURL } = require('node:url');
const { buildGallery } = require('./build-gallery.cjs');
const assert = require('node:assert/strict');

const screens = {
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
