import { test } from 'node:test';
import assert from 'node:assert/strict';
import { commands, commandForKey, fuzzyScore, searchPalette, shortcutLabel } from '../../src/app/renderer/commands.js';

// Spec section 7, in table order.
const keyboardTable = [
  ['Command palette', 'Ctrl+K'], ['New run', 'Ctrl+N'], ['Toggle sidebar', 'Ctrl+B'],
  ['Approve focused approval', 'Ctrl+Enter'], ['Reject with note', 'Ctrl+Shift+Backspace'],
  ['Jump to next item waiting for you', 'Ctrl+Shift+W'], ['Pause or resume run', 'Ctrl+.'], ['Stop run', 'Ctrl+Shift+.'],
  ['Next thread row', 'J'], ['Previous thread row', 'K'], ['Expand or collapse focused thread row', 'Enter'], ['Filter thread', 'F'],
  ['Next diff file', 'Alt+Down'], ['Previous diff file', 'Alt+Up']
];
// RD-05: v0.3 has no tab strip, split view or bottom panel, so Close tab, Toggle split view and Toggle panel are gone.
test('commands for the removed tab strip, split view and bottom panel are gone, and Ctrl+W, Ctrl+J and Ctrl+\\ do nothing', () => {
  for (const id of ['tab.close', 'view.split', 'view.panel']) assert.equal(commands.find(command => command.id === id), undefined, id);
  for (const [k, code] of [['w'], ['j'], ['\\', 'Backslash']]) assert.equal(commandForKey(key(k, { ctrlKey: true, code })), undefined, k);
});
const key = (key, mods = {}) => ({ key, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false, ...mods });

test('every keyboard table action is registered once with its shortcut and is reachable from the palette', () => {
  const ids = new Set();
  for (const command of commands) { assert.ok(!ids.has(command.id), command.id); ids.add(command.id); }
  const palette = searchPalette('', { commands }).filter(item => item.group === 'Commands');
  for (const [title, shortcut] of keyboardTable) {
    const command = commands.find(item => item.title === title);
    assert.ok(command, title);
    assert.equal(shortcutLabel(command), shortcut, title);
    assert.ok(palette.some(item => item.command === command), title + ' is listed in the palette');
  }
  for (const title of ['Switch to Workbench layout', 'Switch to Native layout', 'Use dark theme', 'Use light theme', 'Match Windows theme'])
    assert.ok(commands.some(item => item.title === title), title);
});

test('global shortcuts resolve through the registry and never while typing', () => {
  assert.equal(commandForKey(key('k', { ctrlKey: true }))?.id, 'palette.open');
  assert.equal(commandForKey(key('K', { ctrlKey: true, shiftKey: false }))?.id, 'palette.open');
  assert.equal(commandForKey(key('W', { ctrlKey: true, shiftKey: true }))?.id, 'thread.nextWaiting');
  assert.equal(commandForKey(key('.', { ctrlKey: true }))?.id, 'run.pause');
  assert.equal(commandForKey(key('>', { ctrlKey: true, shiftKey: true, code: 'Period' }))?.id, 'run.stop');
  assert.equal(commandForKey(key('b', { ctrlKey: true, altKey: true })), undefined);
  assert.equal(commandForKey(key('b', { ctrlKey: true }), { typing: true }), undefined);
  // View-scoped keys (J, K, F, Alt+arrows, approval keys) belong to the focused view, not the window.
  for (const event of [key('j'), key('f'), key('ArrowDown', { altKey: true }), key('Enter', { ctrlKey: true }), key('Enter')])
    assert.equal(commandForKey(event), undefined);
});

test('fuzzy matching prefers contiguous word-start matches and rejects non-subsequences', () => {
  assert.equal(fuzzyScore('xyz', 'Toggle sidebar'), 0);
  assert.ok(fuzzyScore('', 'anything') > 0);
  assert.ok(fuzzyScore('tog', 'Toggle sidebar') > fuzzyScore('tog', 'Stop run then go'));
  assert.ok(fuzzyScore('sb', 'Toggle sidebar') > 0);
  assert.ok(fuzzyScore('side', 'Toggle sidebar') > fuzzyScore('sdbr', 'Toggle sidebar'));
  assert.ok(fuzzyScore('RETURNS', 'Fix the returns calculation') > 0, 'matching ignores case');
});

test('results group as Runs, Crews, Agents, Commands and order by score inside each group', () => {
  const runs = [
    { runId: 'r1', goal: 'Upgrade the returns report', state: 'running', agents: [{ agentId: 'lead', name: 'Lead', runtime: 'ollama' }] },
    { runId: 'r2', goal: 'Fix the returns calculation', state: 'awaiting_approval', agents: [{ agentId: 'reviewer', name: 'Reviewer' }] }
  ];
  const results = searchPalette('re', { runs, crews: ['returns-crew', 'other'], agents: ['researcher'], commands });
  const groups = [...new Set(results.map(item => item.group))];
  assert.deepEqual(groups, ['Runs', 'Crews', 'Agents', 'Commands']);
  const agents = results.filter(item => item.group === 'Agents').map(item => item.label);
  assert.deepEqual(agents, ['Reviewer', 'researcher'], 'run agents and catalog agents merge without duplicates');
  assert.deepEqual(searchPalette('calc', { runs, commands }).map(item => item.label), ['Fix the returns calculation']);
  assert.equal(searchPalette('upgrade', { runs })[0].detail, 'Running', 'runs show their state word');
  assert.ok(results.every(item => typeof item.id === 'string' && item.id.length > 0));
  assert.equal(new Set(results.map(item => item.id)).size, results.length, 'option ids are unique');
});

test('RD-04: with no menu bar, > in the palette lists every command, the logs folder and shortcuts included', () => {
  const listed = searchPalette('>', { commands }).map(item => item.command);
  assert.deepEqual(new Set(listed), new Set(commands));
  // QA-01: the log the core writes is one command away.
  assert.ok(listed.some(command => command.id === 'help.logs' && command.title === 'Open logs folder'));
});

test('View lists zoom and full screen with their keys and runs them through the window bridge (UI-54)', () => {
  const view = commands.filter(command => command.menu === 'View').map(command => command.title + ' ' + shortcutLabel(command));
  for (const item of ['Zoom in Ctrl+=', 'Zoom out Ctrl+-', 'Actual size Ctrl+0', 'Full screen F11']) assert.ok(view.includes(item), item);
  const titles = searchPalette('>zoom', { commands }).map(item => item.label);
  assert.deepEqual(titles.filter(title => title.startsWith('Zoom')).sort(), ['Zoom in', 'Zoom out']);
  const all = searchPalette('>', { commands }).map(item => item.label);
  for (const title of ['Zoom in', 'Zoom out', 'Actual size', 'Full screen']) assert.ok(all.includes(title), 'palette lists ' + title);
  const byId = id => commands.find(command => command.id === id);
  assert.equal(byId('view.zoomIn').when({}), !!globalThis.rolecrewWindow, 'unavailable without the bridge');
  const calls = [];
  globalThis.rolecrewWindow = Object.fromEntries(['zoomIn', 'zoomOut', 'zoomReset', 'fullScreen'].map(action => [action, () => calls.push(action)]));
  try {
    for (const id of ['view.zoomIn', 'view.zoomOut', 'view.zoomReset', 'view.fullScreen']) { assert.equal(byId(id).when({}), true); byId(id).run({}); }
    assert.deepEqual(calls, ['zoomIn', 'zoomOut', 'zoomReset', 'fullScreen']);
  } finally { delete globalThis.rolecrewWindow; }
});

test('run sub-tab commands go through the navigation reducer and need an open run', () => {
  const sent = [];
  const ctx = view => ({ runView: view, navigateRun: action => sent.push(action) });
  const byId = id => commands.find(command => command.id === id);
  assert.equal(commandForKey(key('Tab', { ctrlKey: true }))?.id, 'subtab.next');
  assert.equal(commandForKey(key('Tab', { ctrlKey: true, shiftKey: true }))?.id, 'subtab.previous');
  for (const id of ['subtab.next', 'subtab.previous', 'subtab.diff']) byId(id).run(ctx({ tab: 'thread' }));
  assert.deepEqual(sent, [{ type: 'cycleTab', delta: 1 }, { type: 'cycleTab', delta: -1 }, { type: 'selectTab', tab: 'diff' }]);
});

test('expanding a thread row is offered only for a focused expandable row', async () => {
  const { commandContext } = await import('../../src/app/renderer/command-context.js');
  const expand = commands.find(item => item.id === 'thread.expand');
  const rowWith = selector => ({ isConnected: true, closest: () => ({ querySelector: found => found.startsWith(selector) ? {} : null }) });
  assert.equal(expand.when(commandContext({}, rowWith('.thread-content > button[aria-expanded]'))), true);
  assert.equal(expand.when(commandContext({}, rowWith('.rc-expand[aria-expanded]'))), true, 'a conversation tool line expands too');
  assert.equal(expand.when(commandContext({}, rowWith('[data-approve]'))), false, 'an approval row has nothing to expand');
  assert.equal(expand.when(commandContext({}, null)), false, 'no focused row');
  const sent = [];
  globalThis.window = { dispatchEvent: event => sent.push(event.detail.id) };
  globalThis.CustomEvent ??= class { constructor(type, init) { this.type = type; this.detail = init.detail; } };
  expand.run(commandContext({}, rowWith('x')));
  assert.deepEqual(sent, ['thread.expand']);
  delete globalThis.window;
});

test('crew and agent results carry the identity the palette opens', () => {
  const items = searchPalette('', { crews: ['sales', 'support'], agents: ['analyst', 'writer'] });
  assert.deepEqual(items.filter(item => item.group === 'Crews').map(item => item.crewId), ['sales', 'support']);
  assert.deepEqual(items.filter(item => item.group === 'Agents').map(item => item.agentId), ['analyst', 'writer']);
});

test('an agent known only from runs keeps the most recent run it took part in', () => {
  const agent = { agentId: 'reviewer', name: 'Reviewer', runtime: 'codex' };
  const runs = [{ runId: 'old', goal: 'Old', state: 'completed', updatedAt: '2026-11-01T00:00:00Z', agents: [agent] },
    { runId: 'new', goal: 'New', state: 'running', updatedAt: '2026-11-20T00:00:00Z', agents: [agent] }];
  const [item] = searchPalette('reviewer', { runs, agents: ['analyst'] }).filter(result => result.group === 'Agents');
  assert.deepEqual([item.agentId, item.runId], ['reviewer', 'new']);
});

test('no registered shortcut fires from an editable field; only the field itself handles Enter, Shift+Enter, Esc and Ctrl+Enter', () => {
  for (const command of commands.filter(item => item.keys)) {
    const { ctrl = false, shift = false, alt = false, key, code } = command.keys;
    const event = { key: key.length === 1 ? key : key[0].toUpperCase() + key.slice(1), code, ctrlKey: ctrl, shiftKey: shift, altKey: alt, metaKey: false };
    assert.equal(commandForKey(event, { typing: true }), undefined, command.id + ' fired while typing');
  }
});

test('RD-04: every section is a Go to command, so dropping the menu bar and the Agents rail item loses no destination', () => {
  const go = commands.filter(command => command.id.startsWith('go.'));
  assert.deepEqual(go.map(command => command.title),
    ['Go to Home', 'Go to Runs', 'Go to Review', 'Go to Crews', 'Go to Agents', 'Go to Models', 'Go to Settings']);
  const visited = [];
  for (const command of go) command.run({ goTo: section => visited.push(section) });
  assert.deepEqual(visited, ['home', 'runs', 'review', 'crews', 'agents', 'connections', 'settings']);
  assert.equal(searchPalette('>go to agents', { commands })[0].command.id, 'go.agents');
});

test('RD-05: a New run draft is discarded from the palette while one is open', () => {
  const discard = commands.find(command => command.id === 'run.discardDraft');
  assert.equal(discard.title, 'Discard New run draft');
  assert.equal(discard.when({ draftOpen: false }), false);
  assert.equal(discard.when({ draftOpen: true }), true);
  let discarded = 0;
  discard.run({ discardDraft: () => discarded++ });
  assert.equal(discarded, 1);
});
