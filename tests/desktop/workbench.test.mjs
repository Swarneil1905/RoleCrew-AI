import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readLayout, clampLayout, closeTab, runState, selectLayout } from '../../src/app/renderer/workbench-state.js';

test('v1 migrates its frame and theme together and preserves panel preferences', () => {
  for (const theme of ['dark', 'light', 'system']) {
    const migrated = readLayout(JSON.stringify({version: 1, theme, sidebarWidth: 350, panelOpen: false}));
    assert.equal(migrated.version, 2);
    assert.equal(migrated.layout, theme === 'light' ? 'native' : 'workbench');
    assert.equal(migrated.theme, theme);
    assert.equal(migrated.panelOpen, false);
    assert.equal(migrated.sidebarWidth, 350);
  }
});

test('Native starts light once, and subsequent switches preserve the chosen theme across restarts', () => {
  let state = selectLayout(readLayout(null), 'native');
  assert.equal(state.theme, 'light');
  for (const theme of ['dark', 'system', 'light']) {
    state = selectLayout({ ...state, theme }, 'workbench');
    state = selectLayout(readLayout(JSON.stringify(state)), 'native');
    assert.equal(state.theme, theme);
  }
});

test('invalid v2 layout, theme and first-visit flag recover independently', () => {
  const state = readLayout(JSON.stringify({version: 2, theme: 'bad', layout: 'bad', nativeVisited: 'true'}));
  assert.equal(state.layout, 'workbench');
  assert.equal(state.theme, 'system');
  assert.equal(selectLayout(state, 'native').theme, 'light');
  const restored = readLayout('{"version":2,"layout":"native","theme":"dark"}');
  assert.equal(selectLayout(selectLayout(restored, 'workbench'), 'native').theme, 'dark');
});

test('a fresh profile starts dark in Workbench, an invalid theme follows the system, explicit saved themes survive', () => {
  assert.equal(readLayout(null).theme, 'dark');
  assert.equal(clampLayout({ theme: 'unknown' }).theme, 'system');
  for (const theme of ['dark', 'light', 'system']) {
    assert.equal(readLayout(JSON.stringify({ version: 1, theme })).theme, theme);
  }
});

test('layout recovery ignores corrupt, stale, or out-of-range profile data', () => {
  assert.equal(readLayout('{broken').sidebarWidth, 260);
  assert.equal(readLayout('{"version":9,"sidebarWidth":999}').sidebarWidth, 260);
  const layout = readLayout('{"version":1,"sidebarWidth":999,"panelHeight":-1,"sidebarOpen":false}');
  assert.equal(layout.sidebarWidth, 420);
  assert.equal(layout.panelHeight, 120);
  assert.equal(layout.sidebarOpen, false);
  assert.equal(clampLayout({ ...layout, panelHeight: 500 }, 640).panelHeight, 320);
});

test('closing an active editor chooses its neighbor and retains welcome', () => {
  assert.deepEqual(closeTab(['welcome', 'one', 'two'], 'one', 'one'), { tabs: ['welcome', 'two'], active: 'two' });
  assert.deepEqual(closeTab(['welcome', 'one'], 'one', 'one'), { tabs: ['welcome'], active: 'welcome' });
  assert.deepEqual(closeTab(['welcome'], 'welcome', 'welcome'), { tabs: ['welcome'], active: 'welcome' });
});

test('recorded states map to visible labels, including recovery', () => {
  // Without an end reason a completed run cannot say its goal was met (QA-08); an accepted one reads Done through its ending.
  assert.equal(runState('completed').label, 'Ended');
  assert.equal(runState('awaiting_approval').label, 'Waiting for you');
  assert.equal(runState('needs_reconciliation').label, 'Needs reconciliation');
  assert.equal(runState('unknown').label, 'Unknown state');
});
