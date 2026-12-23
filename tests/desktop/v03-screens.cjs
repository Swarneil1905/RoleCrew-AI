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
    await verifyLargerBudget(page);
  } };
}

// Stop a real dispatch at preflight, then follow the owner's action through New run and the host.
async function verifyLargerBudget(page) {
  const title = 'Review the refund report.';
  await page.evaluate(() => localStorage.setItem('rolecrew.settings.v1',
    JSON.stringify({ version: 1, modelApproval: 'everyCall', runBudget: 32000 })));
  await page.reload();
  await page.locator('.status-bar > [data-status=health]:not([data-health=loading])').waitFor();
  await page.keyboard.press('Control+n');
  const summary = page.locator('.launch-summary');
  await page.locator('.launch-form').getByRole('button', { name: /Workspace/ }).click();
  await page.getByText('Use no folder for a text-only goal').click();
  await page.locator('.launch-form').getByLabel('Goal', { exact: true }).fill(title);
  await summary.getByText('32,000 tokens').waitFor();
  await summary.getByText('Ready to start').waitFor();
  await page.locator('nav [data-section=crews]').click();
  await page.evaluate(async () => {
    const crewId = 'bug-fix';
    const { yaml } = await window.rolecrew.request('crews.get', { crewId });
    await window.rolecrew.request('crews.save', { crewId, yaml: yaml + '\nmaxTokens: 16000\n', expectedYaml: yaml });
  });
  await page.keyboard.press('Control+n');
  await summary.getByText('Ready to start').waitFor();
  await summary.getByText('16,000 tokens').waitFor();
  const original = await page.evaluate(async title => {
    return window.rolecrew.request('runs.start', { crewId: 'ollama:qwen3:8b', crewFile: 'bug-fix', workspaceId: 'rolecrew:text-only',
      goal: title + '\n' + 'Order 0041 returned.\n'.repeat(780).trim(), modelApproval: 'everyCall' });
  }, title);
  assert.equal(original.endReason, 'budget');
  await page.reload();
  await page.locator('.run-row', { hasText: title }).click();
  await page.getByRole('button', { name: 'Run again with a larger budget' }).click();
  await summary.getByText('32,000 tokens').waitFor();
  await summary.getByText('Ready to start').waitFor();
  await summary.getByRole('button', { name: /Start run/ }).click();
  await page.waitForFunction(async goal => (await window.rolecrew.request('runs.list', {})).runs
    .some(run => run.goal === goal && run.maxTokens === 32000 && run.state === 'awaiting_approval'), original.goal);
}

// The returns fixture has one applied test and one pending edit. Stopping must keep only the test.
async function verifyKeepChanges(page) {
  const id = await page.evaluate(async () => {
    const client = window.rolecrew;
    const run = (await client.request('runs.list', {})).runs.find(r => r.goal.startsWith('Fix the returns calculation'));
    await client.request('runs.stop', { runId: run.runId });
    return run.runId;
  });
  const banner = page.getByRole('status', { name: 'How this run ended' });
  const keep = banner.getByRole('button', { name: 'Keep changes', exact: true });
  await keep.waitFor();
  const layout = await page.getByRole('table', { name: 'Recorded runs' }).count() ? 'native' : 'workbench';
  for (const [width, height] of [[1280, 800], [1920, 1080], [1440, 900]]) {
    await page.setViewportSize({ width, height });
    await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(() => resolve()))));
    await page.screenshot({ path: require('node:path').resolve(__dirname, '../../artifacts/screens/compare-v03',
      `keep-${layout}-${width}x${height}.png`), animations: 'disabled', scale: 'css' });
  }
  await keep.press('Enter');
  await banner.getByText(/You kept 1 change\./).waitFor();
  await banner.getByText(/You stopped the run/).waitFor();
  assert.equal(await keep.count(), 0);
  assert.equal(await page.evaluate(async runId => (await window.rolecrew.request('runs.get', { runId })).endReason, id), 'accepted');
}

const screens = {
  '08-native': { fixture: 'mockup-v03', clock: '2026-11-28T06:02:30Z', timezone: 'UTC', open: async page => {
    await page.locator('.titlebar').getByRole('button', { name: 'Native', exact: true }).click();
    await page.locator('nav [data-section=runs]').click();
    await page.getByRole('button', { name: 'Fix the returns calculation', exact: true }).press('Enter');
    const detail = page.locator('.native-summary');
    await detail.getByText(/src\/Returns.cs.*\+14.*−3/).waitFor();
    await detail.getByText(/They are not/).waitFor();
    await detail.getByRole('button', { name: 'Approve', exact: true }).waitFor();
    await page.mouse.move(0, 0);
  }, verify: async page => {
    const table = page.getByRole('table', { name: 'Recorded runs' });
    const rows = table.locator('tbody button');
    const detail = page.locator('.native-summary');
    assert.equal(await rows.count(), 4);
    assert.equal(await detail.getByText('Pause').count(), 0);
    await detail.getByRole('button', { name: 'Stop run', exact: true }).press('Enter');
    await detail.getByRole('dialog', { name: 'Confirm stop' }).waitFor();
    await page.keyboard.press('Escape');
    await detail.getByRole('dialog').waitFor({ state: 'hidden' });
    await rows.first().press('ArrowDown');
    assert.equal(await page.evaluate(() => document.activeElement.textContent), 'Q3 donor retention brief');
    await page.keyboard.press('Space');
    await detail.getByText('Pause', { exact: true }).waitFor();
    await rows.nth(1).press('End');
    await page.keyboard.press('Enter');
    await detail.getByText('Export transcript').waitFor();
    assert.equal(await detail.getByText('Stop run').count(), 0);
    await rows.last().press('Home');
    await page.keyboard.press('Enter');
    const search = page.getByRole('textbox', { name: 'Search runs', exact: true });
    await search.fill('donor');
    assert.equal(await rows.count(), 1);
    await search.fill('missing run');
    await page.getByText('No matching runs.').waitFor();
    await search.fill('');
    await table.getByRole('button', { name: 'Run', exact: true }).press('Enter');
    assert.equal(await table.locator('thead th').nth(1).getAttribute('aria-sort'), 'descending');
    await detail.getByText('Review changes').press('Enter');
    await page.locator('#Run-diff[aria-selected=true]').waitFor();
    await page.getByRole('button', { name: 'Fix the returns calculation', exact: true }).press('Enter');
    const pending = await page.evaluate(async () => (await window.rolecrew.request('approvals.list', {})).approvals);
    const request = pending.find(item => item.kind === 'write' && item.files?.includes('src/Returns.cs'));
    assert.ok(request?.approvalId, 'Review leaves the edit pending');
    await detail.getByRole('button', { name: 'Approve', exact: true, disabled: false }).press('Enter');
    await page.waitForFunction(async id => !(await window.rolecrew.request('approvals.list', {})).approvals
      .some(item => item.approvalId === id), request.approvalId);
    await verifyKeepChanges(page);
    await search.fill('donor');
    await page.getByRole('button', { name: 'Export', exact: true }).press('Enter');
    await page.getByRole('status').filter({ hasText: /Transcript for .*donor retention brief.* saved/ }).waitFor();
  } },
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
  '01-run-approval': { fixture: 'mockup-v03', clock: '2026-11-28T06:02:30Z', timezone: 'UTC', open: async page => {
    await page.locator('.run-card').click();
    await page.locator('.run-conversation .rc-approval [data-approve]:enabled').waitFor();
    await page.mouse.move(0, 0);
  }, verify: async page => {
    const card = page.locator('.run-conversation .rc-approval');
    await card.locator('[data-packet]').click();
    await page.getByRole('dialog').getByText('Edit instruction').click();
    await page.getByLabel('Replacement instruction').fill('Keep the original.');
    await page.locator('.approval-card').getByText('Cancel', { exact: true }).click();
    await card.getByRole('button', { name: 'Review changes' }).press('Enter');
    await page.locator('.diff-review [role=status]').filter({ hasText: 'src/Returns.cs' }).waitFor();
    await page.locator('#Run-thread').click();
    await card.getByRole('button', { name: 'Reject', exact: true }).press('Enter');
    await page.getByLabel('Rejection note').fill('Keep the original.');
    await page.locator('.approval-card').getByText('Cancel', { exact: true }).click();
    await card.locator('[data-approve]').press('Control+Enter');
    await page.waitForFunction(async () => !(await window.rolecrew.request('approvals.list', {})).approvals
      .some(item => item.files?.includes('src/Returns.cs')));
  } },
  '01-run-composer': { fixture: 'mockup-v03', clock: '2026-11-28T06:02:30Z', timezone: 'UTC', open: async page => {
    await page.locator('.run-card').click();
    const recipient = page.locator('.run-conversation').getByLabel('Send to');
    await recipient.selectOption('patch-author');
    await page.locator('.rc-composer').getByText('qwen3:8b').waitFor();
    await page.mouse.move(0, 0);
  }, verify: async page => {
    const form = page.locator('.run-conversation .rc-composer');
    const input = form.getByRole('textbox', { name: 'Message the crew' });
    const recipient = form.getByLabel('Send to');
    assert.equal(await recipient.inputValue(), 'patch-author');
    assert.equal(await form.getByRole('button', { name: 'Send' }).isDisabled(), true);
    await recipient.selectOption('all');
    assert.equal(await form.getByText('qwen3:8b').count(), 0);
    await input.fill('Check both receipts');
    await input.press('Shift+Enter');
    assert.equal(await input.inputValue(), 'Check both receipts\n');
    const height = await input.evaluate(el => el.offsetHeight);
    await input.press('Shift+Enter');
    assert.ok(await input.evaluate(el => el.offsetHeight) > height);
    await recipient.selectOption('patch-author');
    await input.press('Control+Enter');
    await page.locator('.composer-hint').filter({ hasText: 'Sent.' }).waitFor();
    assert.equal(await input.inputValue(), '');
    await input.fill('Check the next receipt');
    await input.blur();
    await form.getByRole('button', { name: 'Send' }).click();
    await page.locator('.composer-hint').filter({ hasText: 'Sent.' }).waitFor();
    assert.equal(await input.inputValue(), '');
  } },
  '01-run': { fixture: 'mockup-v03', clock: '2026-11-28T06:02:30Z', timezone: 'UTC', open: async page => {
    await page.locator('.run-card').click();
    await page.locator('.run-graph .rc-wire--flow').waitFor();
    await page.locator('.rc-approval [data-approve]:enabled').waitFor();
    await page.locator('.rc-composer').getByLabel('Send to').selectOption('patch-author');
    await page.locator('.rc-composer').getByText('qwen3:8b').waitFor();
    await page.mouse.move(0, 0);
  }, verify: verifyKeepChanges },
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
  // #316: the reference board is dark. After the capture, check both ways to reach the light palette.
  '01-run-themes': { fixture: 'mockup-v03', clock: '2026-11-28T06:02:30Z', timezone: 'UTC',
    open: page => screens['01-run'].open(page),
    verify: async page => {
      const { themes } = require('../../src/app/design/tokens.json');
      async function chooseTheme(choice) {
        await page.locator('nav [data-section=settings]').click();
        await page.locator('[data-choice=' + choice + ']').click();
        await page.locator('html[data-theme=' + choice + ']').waitFor();
        await page.locator('nav [data-section=runs]').click();
        await page.locator('.runs-list-head').waitFor();
        await page.mouse.move(0, 0);
      }
      async function check(theme) {
        // tokens.test.mjs checks these foreground/background pairs against the 4.5:1 AA threshold.
        const rgb = key => 'rgb(' + themes[theme][key].slice(1).match(/../g).map(c => parseInt(c, 16)).join(', ') + ')';
        for (const [selector, foreground, background] of [
          ['.runs-list-head button', 'text.on-accent', 'accent.solid'],
          ['.rc-titlebar .rc-command', 'text.muted', 'bg.field'],
          ['.rc-titlebar .rc-segmented button[aria-pressed=true]', 'text.primary', 'bg.pressed']
        ]) {
          const actual = await page.locator(selector).evaluate(button => {
            const label = button.querySelector(':scope > span:first-of-type') ?? button;
            return [getComputedStyle(label).color, getComputedStyle(button).backgroundColor];
          });
          assert.deepEqual(actual, [rgb(foreground), rgb(background)], theme + ' ' + selector);
        }
      }
      await page.emulateMedia({ colorScheme: 'dark' });
      await chooseTheme('light');
      await check('light');
      await chooseTheme('system');
      await check('dark');
      await page.emulateMedia({ colorScheme: 'light' });
      await check('light');
    } },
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

// Keep the normal Run regions aligned, then exercise the alternate states through real owner decisions.
for (const [name, layout] of [['01-run', 'workbench'], ['08-native', 'native'], ['04-review', 'review']]) {
  screens[name + '-replies'] = { ...screens[name], verify: async page => {
    const goal = 'Draft a reply for order 4471';
    const run = await page.evaluate(async goal => window.rolecrew.request('runs.start', {
      crewId: 'ollama:reply-check', workspaceId: 'rolecrew:text-only', crewFile: 'writer-critic', goal, modelApproval: 'everyCall'
    }), goal);
    await page.evaluate(async runId => {
      const { approvals } = await window.rolecrew.request('approvals.list', { runId });
      const row = approvals.find(item => item.runId === runId);
      const preview = await window.rolecrew.request('preview.get', { previewId: row.previewId });
      await window.rolecrew.request('approvals.decide', { approvalId: row.approvalId, decision: 'approve', consentScope: preview.consentScope });
    }, run.runId);
    await page.reload();
    if (layout === 'review') {
      await page.locator('nav [data-section=review]').click();
      const row = page.locator('.review-list li').filter({ hasText: 'draft-writer' });
      await row.click();
      const detail = page.locator('.review-detail');
      await detail.getByText(/draft-writer sent no reply/).waitFor();
      await detail.locator('pre').getByText(/order 4471/).waitFor();
      assert.equal(await detail.getByRole('switch').count(), 0);
      const button = detail.locator('[data-approve]').filter({hasText:'Retry'});
      await button.waitFor();
      for (const [width,height] of [[1280,800],[1920,1080],[1440,900]]) {
        await page.setViewportSize({width,height});
        await page.screenshot({ path: require('node:path').resolve(__dirname, '../../artifacts/screens/compare-v03',
          `reply-review-empty-${width}x${height}.png`), animations: 'disabled', scale: 'css' });
      }
      await button.press('Enter');
      await page.waitForFunction(async runId => (await window.rolecrew.request('runs.get', {runId})).replyIssue?.includes('cut off'), run.runId);
      return;
    }
    await page.locator('nav [data-section=runs]').click();
    if (layout === 'workbench') await page.locator('.run-row').filter({ hasText: goal }).click();
    else {
      await page.getByRole('button', { name: goal, exact: true }).press('Enter');
      await page.locator('.native-summary').getByText('Open conversation').press('Enter');
    }
    const banner = page.getByRole('status', { name: 'Reply problem' });
    for (const [kind, words] of [['empty', 'sent no reply'], ['partial', 'cut off']]) {
      await banner.getByText(new RegExp('draft-writer.*' + words)).waitFor();
      await page.locator('.thread-row').filter({hasText: words}).first().waitFor();
      assert.equal(await page.getByText('Accept result', {exact:true}).count(), 0);
      assert.equal(await page.getByText('internal-only').count(), 0);
      if (kind === 'partial') await page.getByText('Your return is eligible', {exact:true}).first().waitFor();
      const retry = page.locator('[data-approve]').filter({hasText:'Retry'}).first();
      await retry.waitFor();
      if (layout === 'native') {
        await page.getByRole('button', { name: 'Open approval', exact: true }).press('Enter');
        await page.waitForFunction(() => document.activeElement?.matches('[data-approve]'));
      }
      for (const [width,height] of [[1280,800],[1920,1080],[1440,900]]) {
        await page.setViewportSize({width,height});
        await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
        if (layout === 'native') {
          const evidence = kind === 'partial' ? 'Your return is eligible' : words;
          await page.locator('.thread-row').filter({ hasText: evidence }).first().evaluate(row => row.scrollIntoView({ block: 'start' }));
        }
        await page.screenshot({ path: require('node:path').resolve(__dirname, '../../artifacts/screens/compare-v03',
          `reply-${layout}-${kind}-${width}x${height}.png`), animations: 'disabled', scale: 'css' });
      }
      await retry.press('Enter');
    }
    await page.waitForFunction(async runId => {
      const { approvals } = await window.rolecrew.request('approvals.list', { runId });
      return approvals.some(p => p.runId === runId && p.agentId === 'draft-critic');
    }, run.runId);
    await page.getByRole('tab', { name: 'Trace', exact: true }).click();
    const tree = page.getByRole('tree', { name: 'Spans' });
    await tree.getByText(/draft-writer sent no reply/).click();
    await page.locator('.span-details p').filter({ hasText: /draft-writer sent no reply.*length limit/ }).waitFor();
    await tree.getByText(/draft-writer.*cut off/).click();
    await page.locator('.span-details p').filter({ hasText: /draft-writer.*cut off/ }).waitFor();
  } };
}

async function cartApproval(page, runId, kind) {
  const until = Date.now() + 30000;
  while (Date.now() < until) {
    const { approvals } = await page.evaluate(runId => window.rolecrew.request('approvals.list', { runId }), runId);
    const row = approvals.find(row => row.runId === runId && row.kind === kind);
    if (row) return row;
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  assert.fail('Timed out waiting for ' + kind + ' on the cart run');
}

async function startCart(page, desktop, modelApproval) {
  const profile = await desktop.evaluate(({ app }) => app.getPath('userData'));
  const workspaceId = require('node:path').join(profile, 'cart-service');
  const goal = 'Fix the order subtotal';
  const { runId } = await page.evaluate(async params => {
    const call = (method, data) => window.rolecrew.request(method, data);
    const run = await call('runs.start', params);
    if (params.modelApproval === 'everyCall') {
      const [row] = (await call('approvals.list', { runId: run.runId })).approvals;
      const preview = await call('preview.get', { previewId: row.previewId });
      await call('approvals.decide', { approvalId: row.approvalId, decision: 'approve', consentScope: preview.consentScope });
    }
    return run;
  }, { crewId: 'ollama:line-check', workspaceId, goal, modelApproval });
  assert.deepEqual((await cartApproval(page, runId, 'write')).files, ['cart.py']);
  await page.reload();
  return { runId, goal };
}

async function captureRunView(page, view) {
  for (const [width, height] of [[1280, 800], [1920, 1080], [1440, 900]]) {
    await page.setViewportSize({ width, height });
    await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
    await page.screenshot({ path: require('node:path').resolve(__dirname, '../../artifacts/screens/compare-v03',
      `${view}-${width}x${height}.png`), animations: 'disabled', scale: 'css' });
  }
}

// QA-22. Stop at the next model approval so we can inspect exactly what the writer would receive.
for (const [name, view] of [['01-run', 'conversation'], ['01-run', 'changes'], ['04-review', 'review'], ['08-native', 'native']]) {
  screens[name + (view === 'changes' ? '-changes' : '') + '-reject'] = { ...screens[name], verify: async (page, desktop) => {
    const { runId, goal } = await startCart(page, desktop, 'everyCall');
    if (view === 'review') {
      await page.locator('nav [data-section=review]').click();
      await page.locator('.review-list li').filter({ hasText: 'cart.py' }).click();
    } else {
      await page.locator('nav [data-section=runs]').click();
      if (view === 'native') {
        await page.getByRole('button', { name: goal, exact: true }).press('Enter');
        await page.locator('.native-summary').getByText('Review changes').press('Enter');
      } else {
        await page.locator('.run-row').filter({ hasText: goal }).click();
        const card = page.locator('.rc-approval').filter({ hasText: 'cart.py' });
        await card.getByRole('button', { name: view === 'conversation' ? 'Reject' : 'Review changes', exact: true }).press('Enter');
      }
    }
    if (view !== 'conversation') await page.getByRole('button', { name: 'Reject with note', exact: true }).press('Enter');
    const note = '  Keep the function name.\nOnly change the return line.  ';
    await page.getByLabel('Rejection note').fill(note);
    await captureRunView(page, 'reject-' + view);
    await page.getByRole('button', { name: 'Confirm rejection' }).press('Enter');
    const { previewId } = await cartApproval(page, runId, 'every_step');
    const { packet } = await page.evaluate(previewId => window.rolecrew.request('preview.get', { previewId }), previewId);
    assert.ok(packet.includes('propose_write returned\n') && packet.includes(note), packet);
  } };
}

// QA-21. Keep the canvas comparison, then exercise the same CRLF proposal in each view.
for (const [name, layout] of [['01-run', 'workbench'], ['04-review', 'review'], ['08-native', 'native']]) {
  screens[name + '-endings'] = { ...screens[name], verify: async (page, desktop) => {
    const { goal } = await startCart(page, desktop, 'never');
    const capture = view => captureRunView(page, 'endings-' + view);
    async function counts(region) {
      await region.getByText(/^\+\d+$/).first().waitFor();
      for (const text of ['+1', '−1']) assert.equal(await region.getByText(text, { exact: true }).count(), 1, await region.innerText());
    }
    if (layout === 'review') {
      await page.locator('nav [data-section=review]').click();
      await page.locator('.review-list li').filter({ hasText: 'cart.py' }).click();
      const patch = page.locator('.review-patch');
      await patch.getByText(/return price \* quantity/).waitFor();
      await counts(patch);
      await capture(layout);
      return;
    }
    await page.locator('nav [data-section=runs]').click();
    if (layout === 'native') {
      await page.getByRole('button', { name: goal, exact: true }).press('Enter');
      const detail = page.locator('.native-summary');
      await detail.getByText(/cart.py · \+/).waitFor();
      assert.match(await detail.innerText(), /cart\.py · \+1 −1/);
      await capture(layout);
      await detail.getByText('Review changes').press('Enter');
    } else {
      await page.locator('.run-row').filter({ hasText: goal }).click();
      const card = page.locator('.rc-approval');
      await counts(card);
      await card.getByText(/return price \+ quantity/).waitFor();
      await card.getByText(/return price \* quantity/).waitFor();
      await capture(layout);
      await card.getByRole('button', { name: 'Review changes' }).press('Enter');
    }
    const title = page.locator('.diff-title').filter({ hasText: 'cart.py' });
    await counts(title);
    await capture(layout + '-changes');
  } };
}

// QA-23. Exercise the last speaker's formatted marker through the real huddle selector.
for (const [name, layout] of [['01-run','workbench'], ['08-native','native']]) {
  screens[name + '-huddle'] = { ...screens[name], verify: async page => {
    const title = 'Compare return rates';
    const { runId } = await page.evaluate(title => window.rolecrew.request('runs.start', {
      crewId: 'ollama:marker-check', crewFile: 'analyst-debate', workspaceId: 'rolecrew:text-only',
      goal: title + '\nNorth!B2 = 12 returns from 200 orders\nSouth!B2 = 9 returns from 90 orders', modelApproval: 'never'
    }), title);
    const getRun = () => page.evaluate(runId => window.rolecrew.request('runs.get', { runId }), runId);
    const until = Date.now() + 30000;
    let run = await getRun();
    while (!run.endReason && Date.now() < until) {
      await new Promise(resolve => setTimeout(resolve, 100));
      run = await getRun();
    }
    assert.equal(run.endReason, 'crew_finished');
    await page.reload();
    await page.locator('nav [data-section=runs]').click();
    const check = async region => {
      await region.getByText(/South returned 10%/).first().waitFor();
      assert.doesNotMatch(await region.innerText(), /Huddle complete/i);
    };
    if (layout === 'native') {
      await page.getByRole('button', { name: title, exact: true }).press('Enter');
      await check(page.locator('.native-latest'));
      await captureRunView(page, 'huddle-summary');
      await page.getByRole('button', { name: 'Open run ' + title }).press('Enter');
    } else await page.locator('.run-row').filter({ hasText: title }).click();
    const accept = page.getByRole('button', {name: 'Accept result', exact: true});
    await accept.waitFor();
    await check(page.locator('.briefing'));
    await captureRunView(page, 'huddle-' + layout + '-briefing');
    await page.getByRole('button', {name: 'Back to conversation'}).press('Enter');
    await check(layout === 'native'
      ? page.locator('.thread-content').filter({ hasText: 'South returned 10%' })
      : page.locator('.thread-viewport'));
    await captureRunView(page, 'huddle-' + layout);
    await accept.press('Enter');
    await accept.waitFor({state:'hidden'});
    assert.equal((await getRun()).endReason, 'accepted');
  } };
}

module.exports = { screens };
