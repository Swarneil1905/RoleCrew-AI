const { test } = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const { createRequire } = require('node:module');
const appDir = path.resolve(__dirname, '../../src/app');
const { _electron } = createRequire(path.join(appDir, 'package.json'))('playwright-core');

// UI-40, RD-04: there is no menu bar; every command is in the palette. The edit keys in inputs and the zoom and full screen keys still work.
test('the app has no native menu, keeps its edit, zoom and full screen keys and lists zoom in View', async () => {
  const env = {...process.env};
  delete env.ELECTRON_RUN_AS_NODE;
  const desktop = await _electron.launch({args: [appDir, '--fixture', 'bug-fix-waiting', '--disable-gpu', '--force-device-scale-factor=1'], env});
  try {
    const page = await desktop.firstWindow();
    // Off screen, so the run does not flash over the owner's work.
    await desktop.evaluate(({BrowserWindow}) => BrowserWindow.getAllWindows().forEach(w => w.setPosition(-4000, -4000)));
    page.setDefaultTimeout(60000);
    assert.equal(await desktop.evaluate(({Menu}) => Menu.getApplicationMenu()), null, 'no native application menu');
    assert.equal(await desktop.evaluate(({BrowserWindow}) => BrowserWindow.getAllWindows()[0].isMenuBarVisible()), false);
    // The OS frame stays, so the window controls and dragging are the OS's own.
    assert.ok(await desktop.evaluate(({BrowserWindow}) => { const w = BrowserWindow.getAllWindows()[0];
      return w.getBounds().height > w.getContentBounds().height; }), 'the window keeps its OS frame');
    await page.locator('.status-bar > [data-status=health]:not([data-health=loading])', {hasText: 'Core connected'}).waitFor();
    await page.locator('.run-row').first().click();
    const composer = page.locator('.composer textarea');
    await composer.fill('first draft');
    await composer.press('Control+A');
    await composer.press('Control+C');
    const clipboard = () => desktop.evaluate(({clipboard}) => clipboard.readText());
    for (let tries = 50; tries && await clipboard() !== 'first draft'; tries--) await page.waitForTimeout(40);
    assert.equal(await clipboard(), 'first draft', 'Ctrl+C copies');
    await composer.press('Delete');
    assert.equal(await composer.inputValue(), '');
    await composer.press('Control+V');
    await composer.press('Control+V');
    assert.equal(await composer.inputValue(), 'first draftfirst draft', 'copy and paste');
    await composer.press('Control+Z');
    assert.equal(await composer.inputValue(), 'first draft', 'undo');

    // Zoom and full screen are window keys handled in main; Playwright's keys skip that hook, so send them as the OS would.
    const key = (keyCode, modifiers = []) => desktop.evaluate(({BrowserWindow}, [keyCode, modifiers]) => {
      const contents = BrowserWindow.getAllWindows()[0].webContents;
      contents.sendInputEvent({type: 'keyDown', keyCode, modifiers}); contents.sendInputEvent({type: 'keyUp', keyCode, modifiers});
    }, [keyCode, modifiers]);
    // Record full screen instead of entering it, so the test never covers the owner's screen.
    await desktop.evaluate(({BrowserWindow}) => { const w = BrowserWindow.getAllWindows()[0]; let on = false;
      w.isFullScreen = () => on; w.setFullScreen = value => { on = value; }; });
    const window = fn => desktop.evaluate(({BrowserWindow}, fn) => BrowserWindow.getAllWindows()[0][fn](), fn);
    const zoom = () => desktop.evaluate(({BrowserWindow}) => BrowserWindow.getAllWindows()[0].webContents.getZoomLevel());
    const settle = async (read, expected, message) => {
      for (let tries = 50; tries && !expected(await read()); tries--) await page.waitForTimeout(40);
      assert.ok(expected(await read()), message);
    };
    await key('0', ['control']);
    await settle(zoom, level => level === 0, 'Ctrl+0 resets');
    await key('=', ['control']);
    await settle(zoom, level => level > 0, 'Ctrl+= zooms in');
    await key('-', ['control']); await key('-', ['control']);
    await settle(zoom, level => level < 0, 'Ctrl+- zooms out');
    await key('0', ['control']);
    await settle(zoom, level => level === 0, 'Ctrl+0 resets');
    await key('F11');
    await settle(() => window('isFullScreen'), on => on, 'F11 enters full screen');
    await key('F11');
    await settle(() => window('isFullScreen'), on => !on, 'F11 leaves full screen');

    // The palette reaches the same window actions through the preload bridge (UI-54).
    const viewItem = async name => {
      await page.locator('.rc-titlebar .rc-command').click();
      await page.getByRole('combobox', {name: 'Search runs, crews and commands'}).fill('>' + name);
      await page.getByRole('option', {name: new RegExp('^' + name)}).first().click();
    };
    await viewItem('Zoom in');
    await settle(zoom, level => level > 0, 'Palette: Zoom in');
    await viewItem('Actual size');
    await settle(zoom, level => level === 0, 'Palette: Actual size');
    await viewItem('Full screen');
    await settle(() => window('isFullScreen'), on => on, 'Palette: Full screen');
  } finally { await desktop.close(); }
});
