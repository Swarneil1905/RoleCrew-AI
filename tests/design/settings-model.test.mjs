import assert from 'node:assert/strict';
import { test } from 'node:test';
import { categories, defaultSettings, readSettings, searchSettings, settingDefs, shortcutRows, startSection } from '../../src/app/renderer/settings-model.mjs';
import { commands, shortcutLabel } from '../../src/app/renderer/commands.js';

test('the seven categories come in the specified order', () => {
  assert.deepEqual(categories.map(category => category.label),
    ['General', 'Runs and approvals', 'Appearance', 'Privacy and data', 'Keyboard', 'Updates', 'About']);
});

test('every setting has a label, a description and a known category', () => {
  const ids = new Set(categories.map(category => category.id));
  const seen = new Set();
  for (const def of settingDefs) {
    assert.ok(ids.has(def.category), def.id);
    assert.ok(def.label && def.description && def.section, def.id);
    assert.ok(!seen.has(def.id), `duplicate ${def.id}`);
    seen.add(def.id);
  }
  for (const id of ids) if (id !== 'keyboard') assert.ok(settingDefs.some(def => def.category === id), `${id} has settings`);
});

test('missing, malformed or hostile stored settings fall back to defaults', () => {
  assert.deepEqual(readSettings(null), defaultSettings);
  assert.deepEqual(readSettings('not json'), defaultSettings);
  assert.deepEqual(readSettings('{"version":9}'), defaultSettings);
  const read = readSettings(JSON.stringify({ version: 1, startView: 'nowhere', density: 'huge', confirmStop: 'yes',
    runBudget: -5, crewBudget: 1.5, autonomy: 'rm -rf', defaultWorkspace: 7, askCloud: null, textSize: 333, codeFont: 'Comic Sans' }));
  assert.deepEqual(read, defaultSettings);
});

test('valid stored settings survive a round trip', () => {
  const saved = { ...defaultSettings, startView: 'review', density: 'compact', confirmStop: false, autonomy: 'watch-only',
    runBudget: 8000, crewBudget: 16000, askCloud: false, defaultWorkspace: 'C:\work\repo', textSize: 125, codeFont: 'consolas' };
  assert.deepEqual(readSettings(JSON.stringify(saved)), saved);
});

test('text size and code font default to 100% and the bundled font, and accept a select value (UI-51)', () => {
  assert.equal(defaultSettings.textSize, 100);
  assert.equal(defaultSettings.codeFont, 'jetbrains');
  assert.equal(readSettings(JSON.stringify({ version: 1, textSize: '110' })).textSize, 110, 'a select hands back a string');
  assert.equal(readSettings(JSON.stringify({ version: 1, textSize: 105 })).textSize, 100, 'only the listed sizes');
  const byId = Object.fromEntries(settingDefs.map(def => [def.id, def]));
  assert.deepEqual(byId.textSize.options.map(option => option[1]), ['90%', '100%', '110%', '125%', '150%']);
  assert.equal(byId.textSize.description, 'Scales the whole app.');
  assert.equal(byId.codeFont.description, 'Used in diffs, logs and model names.');
});

test('budgets are positive whole numbers or empty', () => {
  assert.equal(readSettings(JSON.stringify({ version: 1, runBudget: 0 })).runBudget, null);
  assert.equal(readSettings(JSON.stringify({ version: 1, runBudget: '5' })).runBudget, null);
  assert.equal(readSettings(JSON.stringify({ version: 1, runBudget: 5 })).runBudget, 5);
});

test('start-up view picks the opening section, and last used keeps the saved one', () => {
  assert.equal(startSection('last', 'agents'), 'agents');
  assert.equal(startSection('review', 'agents'), 'review');
  assert.equal(startSection('bogus', 'agents'), 'agents');
});

test('search matches label and description across categories, all words required', () => {
  const ids = query => searchSettings(query).map(def => def.id);
  assert.ok(ids('File approvals').includes('fileApprovals'));
  assert.ok(ids('theme').includes('theme'));
  assert.ok(ids('THEME').includes('theme'));
  assert.ok(ids('billed').length > 0, 'a word only in a description still matches');
  assert.deepEqual(ids(''), settingDefs.map(def => def.id));
  assert.deepEqual(ids('zzzz-nothing'), []);
  const narrow = ids('confirm stop');
  assert.ok(narrow.includes('confirmStop'));
  assert.ok(narrow.length < settingDefs.length);
  const cats = new Set(searchSettings('run').map(def => def.category));
  assert.ok(cats.size > 1, 'results span categories');
});

test('keyboard rows come from the command registry', () => {
  const rows = shortcutRows(commands, shortcutLabel);
  assert.ok(rows.length > 5);
  const palette = rows.find(row => row.id === 'palette.open');
  assert.equal(palette.keys, 'Ctrl+K');
  assert.equal(palette.label, 'Command palette');
  assert.ok(rows.every(row => row.keys));
});

test('layout and theme are settings backed by the layout profile, the rest by this file', () => {
  const byId = Object.fromEntries(settingDefs.map(def => [def.id, def]));
  assert.equal(byId.layout.store, 'layout');
  assert.equal(byId.theme.store, 'layout');
  assert.equal(byId.density.store, 'settings');
  for (const key of Object.keys(defaultSettings).filter(key => key !== 'version')) {
    assert.ok(settingDefs.some(def => def.store === 'settings' && def.id === key), `${key} has a row`);
  }
});

test('the start-up view overrides the saved section, even with nothing saved', async () => {
  const { restoreNavigation } = await import('../../src/app/renderer/navigation.js');
  const saved = JSON.stringify({ version: 1, section: 'agents', openRuns: [], activeRunId: null, panelTab: 'Trace' });
  assert.equal(restoreNavigation(saved).section, 'agents');
  assert.equal(restoreNavigation(saved, 'last').section, 'agents');
  assert.equal(restoreNavigation(saved, 'review').section, 'review');
  assert.equal(restoreNavigation(null, 'crews').section, 'crews');
  assert.equal(restoreNavigation('{bad', 'connections').section, 'connections');
});

test('the cloud setting carries no apology caption', () => {
  assert.equal(settingDefs.find(def => def.id === 'askCloud').note, undefined);
});

test('every Settings row changes real behaviour: no notes, and no update channel the build cannot use', () => {
  assert.deepEqual(settingDefs.filter(def => def.note).map(def => def.id), []);
  assert.equal(settingDefs.some(def => def.id === 'updateChannel'), false);
  assert.equal('updateChannel' in defaultSettings, false);
});
