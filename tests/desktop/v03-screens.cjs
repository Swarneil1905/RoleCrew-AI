// How to put the app in the state each v0.3 target shows (RD-01).
// A screen issue adds its entry here, then sets "done": true for it in docs/design/mockups/v0.3/screens.json.
// From then on CI fails when the app drifts from that target.
//
// Entry shape: name: { fixture: 'fixture-name', open: async page => { ...clicks that reach the state... } }
const { pathToFileURL } = require('node:url');
const { buildGallery } = require('./build-gallery.cjs');

const screens = {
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
