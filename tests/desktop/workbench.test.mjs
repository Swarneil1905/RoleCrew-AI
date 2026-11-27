import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readLayout, clampLayout, closeTab, runState } from '../../src/app/renderer/workbench-state.js';

test('a fresh or invalid profile follows the system, explicit saved themes survive', () => {
  assert.equal(readLayout(null).theme, 'system');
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
  assert.equal(runState('completed').label, 'Done');
  assert.equal(runState('awaiting_approval').label, 'Waiting for you');
  assert.equal(runState('needs_reconciliation').label, 'Needs reconciliation');
  assert.equal(runState('unknown').label, 'Unknown state');
});
