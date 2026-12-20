import { runStateOf } from './run-end-model.mjs';
import { runTitle } from './layouts/native-model.mjs';
// One definition per action. The command palette and window shortcuts read this list; `menu` is a command's category.
// `scope: 'view'` shortcuts are handled by the focused view (thread, diff); the palette sends them the same command id.
// `when` says whether the action can run now; the palette lists unavailable commands as disabled.
const control = id => `[data-command="${id}"]:not(:disabled)`;
const runControl = id => ({ run: ctx => ctx.click(control(id)), when: ctx => ctx.exists(control(id)) });
const viewCommand = (id, region) => ({ run: ctx => ctx.view(id), when: ctx => ctx.exists(region) });
const inFocusedRow = selector => ({ run: ctx => ctx.clickIn(selector), when: ctx => ctx.existsIn(selector) });
const thread = '.thread-viewport', diff = '.diff-review';
// Zoom and full screen act on the window through the preload bridge; main also handles their keys before the page sees them.
const windowCommand = action => ({ run: () => globalThis.rolecrewWindow[action](), when: () => !!globalThis.rolecrewWindow });
// Per-run sub-tab and split actions go through the navigation reducer for the open run.
const runView = (action, extra = () => true) => ({ run: ctx => ctx.navigateRun(action(ctx)), when: ctx => !!ctx.runView && extra(ctx) });

export const commands = [
  { id: 'palette.open', title: 'Command palette', keys: { ctrl: true, key: 'k' }, menu: 'View', run: ctx => ctx.openPalette() },
  { id: 'run.new', title: 'New run', keys: { ctrl: true, key: 'n' }, menu: 'File', run: ctx => ctx.newRun() },
  { id: 'tab.close', title: 'Close tab', keys: { ctrl: true, key: 'w' }, menu: 'File', run: ctx => ctx.closeTab(), when: ctx => !!ctx.activeRunId },
  { id: 'run.export', title: 'Export transcript', menu: 'File', ...runControl('run.export') },
  // The runs list keeps itself current from run events; this asks the core again, as its Refresh button used to.
  { id: 'runs.refresh', title: 'Refresh runs', menu: 'Run', run: ctx => ctx.view('runs.refresh'), when: ctx => ctx.exists('.runs-list') },
  { id: 'view.sidebar', title: 'Toggle sidebar', keys: { ctrl: true, key: 'b' }, menu: 'View', run: ctx => ctx.toggleSidebar() },
  { id: 'view.panel', title: 'Toggle panel', keys: { ctrl: true, key: 'j' }, menu: 'View', run: ctx => ctx.togglePanel() },
  { id: 'layout.workbench', title: 'Switch to Workbench layout', menu: 'View', run: ctx => ctx.setLayout('workbench') },
  { id: 'layout.native', title: 'Switch to Native layout', menu: 'View', run: ctx => ctx.setLayout('native') },
  { id: 'theme.dark', title: 'Use dark theme', menu: 'View', run: ctx => ctx.setTheme('dark') },
  { id: 'theme.light', title: 'Use light theme', menu: 'View', run: ctx => ctx.setTheme('light') },
  { id: 'theme.system', title: 'Match Windows theme', menu: 'View', run: ctx => ctx.setTheme('system') },
  { id: 'approval.approve', title: 'Approve focused approval', keys: { ctrl: true, key: 'enter' }, scope: 'view', menu: 'Run',
    ...inFocusedRow('[data-approve]') },
  { id: 'approval.reject', title: 'Reject with note', keys: { ctrl: true, shift: true, key: 'backspace' }, scope: 'view', menu: 'Run',
    ...inFocusedRow('[data-reject]') },
  { id: 'thread.nextWaiting', title: 'Jump to next item waiting for you', keys: { ctrl: true, shift: true, key: 'w' }, menu: 'Run',
    ...viewCommand('thread.nextWaiting', thread) },
  { id: 'run.pause', title: 'Pause or resume run', keys: { ctrl: true, key: '.', code: 'Period' }, menu: 'Run', ...runControl('run.pause') },
  { id: 'run.stop', title: 'Stop run', keys: { ctrl: true, shift: true, key: '.', code: 'Period' }, menu: 'Run', ...runControl('run.stop') },
  { id: 'thread.next', title: 'Next thread row', keys: { key: 'j' }, scope: 'view', ...viewCommand('thread.next', thread) },
  { id: 'thread.previous', title: 'Previous thread row', keys: { key: 'k' }, scope: 'view', ...viewCommand('thread.previous', thread) },
  { id: 'thread.filter', title: 'Filter thread', keys: { key: 'f' }, scope: 'view', ...viewCommand('thread.filter', thread) },
  { id: 'thread.expand', title: 'Expand or collapse focused thread row', keys: { key: 'enter' }, scope: 'view',
    run: ctx => ctx.view('thread.expand'), when: ctx => ctx.existsIn('.thread-content > button[aria-expanded]') },
  { id: 'diff.next', title: 'Next diff file', keys: { alt: true, key: 'arrowdown' }, scope: 'view', ...viewCommand('diff.next', diff) },
  { id: 'diff.previous', title: 'Previous diff file', keys: { alt: true, key: 'arrowup' }, scope: 'view', ...viewCommand('diff.previous', diff) },
  { id: 'subtab.next', title: 'Next run view', keys: { ctrl: true, key: 'tab' }, menu: 'View', ...runView(ctx => ({ type: 'cycleTab', delta: 1 })) },
  { id: 'subtab.previous', title: 'Previous run view', keys: { ctrl: true, shift: true, key: 'tab' }, ...runView(() => ({ type: 'cycleTab', delta: -1 })) },
  { id: 'view.split', title: 'Toggle split view', keys: { ctrl: true, key: '\\', code: 'Backslash' }, menu: 'View',
    ...runView(() => ({ type: 'toggleSplit' }), ctx => ctx.runView.tab !== 'inspector') },
  ...['Thread', 'Diff', 'Ledger', 'Inspector'].map(name => ({ id: 'subtab.' + name.toLowerCase(), title: 'Show ' + name,
    ...runView(() => ({ type: 'selectTab', tab: name.toLowerCase() })) })),
  ...[['zoomIn', 'Zoom in', '='], ['zoomOut', 'Zoom out', '-'], ['zoomReset', 'Actual size', '0']].map(([action, title, key]) =>
    ({ id: 'view.' + action, title, keys: { ctrl: true, key }, menu: 'View', ...windowCommand(action) })),
  { id: 'view.fullScreen', title: 'Full screen', keys: { key: 'f11' }, menu: 'View', ...windowCommand('fullScreen') },
  // Every section, Agents included, is one command away; the rail shows the sections people use most.
  ...[['home', 'Home'], ['runs', 'Runs'], ['review', 'Review'], ['crews', 'Crews'], ['agents', 'Agents'], ['connections', 'Models'], ['settings', 'Settings']]
    .map(([section, name]) => ({ id: 'go.' + section, title: 'Go to ' + name, menu: 'Go', run: ctx => ctx.goTo?.(section) })),
  { id: 'help.shortcuts', title: 'Keyboard shortcuts', menu: 'Help', run: ctx => ctx.openPalette('>') },
  { id: 'help.logs', title: 'Open logs folder', menu: 'Help', run: () => globalThis.rolecrewDiagnostics?.openLogs() }
];


const keyNames = { enter: 'Enter', backspace: 'Backspace', arrowdown: 'Down', arrowup: 'Up', tab: 'Tab' };
export function shortcutLabel({ keys }) {
  if (!keys) return '';
  return [keys.ctrl && 'Ctrl', keys.shift && 'Shift', keys.alt && 'Alt', keyNames[keys.key] || keys.key.toUpperCase()].filter(Boolean).join('+');
}

function matches(keys, event) {
  if (!!keys.ctrl !== (event.ctrlKey || event.metaKey) || !!keys.alt !== event.altKey) return false;
  if (keys.code ? event.code !== keys.code && event.key !== keys.key : event.key.toLowerCase() !== keys.key) return false;
  // Shift changes the produced character, so compare it explicitly for every shortcut.
  return !!keys.shift === event.shiftKey;
}

// Window-level shortcuts. View-scoped keys stay with the focused view, and nothing fires while the user types.
export function commandForKey(event, { typing = false } = {}) {
  if (typing) return undefined;
  return commands.find(command => command.keys && command.scope !== 'view' && matches(command.keys, event));
}

// Subsequence match: contiguous runs and word starts score higher; 0 means no match.
export function fuzzyScore(query, text) {
  const needle = query.trim().toLowerCase();
  if (!needle) return 1;
  const haystack = text.toLowerCase();
  let score = 0, from = 0, streak = 0;
  for (const character of needle) {
    if (character === ' ') continue;
    const index = haystack.indexOf(character, from);
    if (index < 0) return 0;
    streak = index === from ? streak + 1 : 1;
    score += 1 + streak * 2 + (index === 0 || /[\s\-_/.]/.test(haystack[index - 1]) ? 4 : 0);
    from = index + 1;
  }
  return score + (haystack.startsWith(needle) ? 8 : 0) - haystack.length / 100;
}

const limit = 8;

function rank(items, query, max = limit) {
  return items.map((item, order) => ({ ...item, score: fuzzyScore(query, item.label + ' ' + (item.keywords || '')), order }))
    .filter(item => item.score > 0).sort((a, b) => b.score - a.score || a.order - b.order).slice(0, max);
}

// '>' limits the palette to commands, each with its shortcut.
export function searchPalette(text, { runs = [], crews = [], agents = [], commands: list = [] } = {}) {
  const commandsOnly = text.startsWith('>');
  const query = commandsOnly ? text.slice(1) : text;
  const agentItems = new Map();
  // A recorded participant keeps the most recently updated run it took part in, so it can be shown even when it is
  // not a saved agent.
  const time = run => Date.parse(run.updatedAt) || 0;
  for (const run of [...runs].sort((a, b) => time(b) - time(a))) for (const agent of run.agents || [])
    if (!agentItems.has(agent.agentId))
      agentItems.set(agent.agentId, { label: agent.name || agent.agentId, detail: agent.runtime || '', agentId: agent.agentId, runId: run.runId });
  for (const agentId of agents) if (!agentItems.has(agentId)) agentItems.set(agentId, { label: agentId, detail: 'Saved agent', agentId });
  const groups = commandsOnly ? [] : [
    ['Runs', runs.map(run => ({ id: 'run:' + run.runId, label: runTitle(run.goal), detail: runStateOf(run).label,
      keywords: run.runId, run }))],
    ['Crews', crews.map(crewId => ({ id: 'crew:' + crewId, label: crewId, detail: 'Crew', crewId }))],
    ['Agents', [...agentItems.values()].map(item => ({ ...item, id: 'agent:' + item.agentId }))]
  ];
  groups.push(['Commands', list.map(command => ({ id: 'command:' + command.id, label: command.title, detail: shortcutLabel(command), command }))]);
  return groups.flatMap(([group, items]) => rank(items, query, group === 'Commands' ? Infinity : limit).map(item => ({ ...item, group })));
}
