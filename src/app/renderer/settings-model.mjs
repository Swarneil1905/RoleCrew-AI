// Settings catalog and persistence. `store: 'layout'` rows live in the layout profile (workbench-state.js);
// `store: 'settings'` rows live in this file's profile. Search runs over the same catalog the screen renders.
export const categories = [
  { id: 'general', label: 'General' }, { id: 'runs', label: 'Runs and approvals' }, { id: 'appearance', label: 'Appearance' },
  { id: 'privacy', label: 'Privacy and data' }, { id: 'keyboard', label: 'Keyboard' }, { id: 'updates', label: 'Updates' },
  { id: 'about', label: 'About' }
];

export const startViews = [['last', 'Where I left off'], ['runs', 'Runs'], ['review', 'Review'], ['crews', 'Crews'],
  ['agents', 'Agents'], ['connections', 'Models']];
const autonomies = [['watch-only', 'Watch only'], ['approve-key-steps', 'Approve key steps'], ['approve-everything', 'Approve everything']];
export const textSizes = [90, 100, 110, 125, 150];
// Code fonts the app can count on: the bundled JetBrains Mono and Consolas, which ships with Windows.
export const codeFonts = { jetbrains: '"JetBrains Mono", Consolas, monospace', consolas: 'Consolas, monospace' };
const row = (id, category, section, label, description, rest) => ({ id, category, section, label, description, store: 'settings', ...rest });

export const settingDefs = [
  row('startView', 'general', 'Start-up', 'Start-up view', 'The view RoleCrew opens to.',
    { kind: 'select', options: startViews, restart: 'Used next time you open RoleCrew.' }),
  row('defaultWorkspace', 'general', 'Start-up', 'Default workspace', 'Prefilled in the new run form. A folder path or label.', { kind: 'text' }),
  row('confirmStop', 'general', 'Runs', 'Confirm before stopping a run', 'Ask once before a run is stopped.', { kind: 'toggle' }),
  { id: 'layout', category: 'appearance', section: 'Layout', label: 'Layout', store: 'layout', kind: 'layout',
    description: 'Workbench keeps runs, files and panels side by side. Native is a quieter single column.' },
  { id: 'theme', category: 'appearance', section: 'Theme', label: 'Theme', store: 'layout', kind: 'theme',
    description: 'Follow the system, or always use dark or light.' },
  row('textSize', 'appearance', 'Theme', 'Text size', 'Scales the whole app.',
    { kind: 'select', options: textSizes.map(size => [String(size), size + '%']) }),
  row('codeFont', 'appearance', 'Theme', 'Code font', 'Used in diffs, logs and model names.',
    { kind: 'select', options: [['jetbrains', 'JetBrains Mono'], ['consolas', 'Consolas']] }),
  row('density', 'appearance', 'Theme', 'Density', 'Compact tightens row spacing in lists and tables.',
    { kind: 'select', options: [['comfortable', 'Comfortable'], ['compact', 'Compact']] }),
  { id: 'resetLayout', category: 'appearance', section: 'Reset', label: 'Reset layout', store: 'layout', kind: 'action',
    description: 'Restore panel sizes and the default layout and theme.', action: 'Reset layout' },
  row('autonomy', 'runs', 'Defaults for new crews', 'Default autonomy', 'How much a new crew may do before it asks you.',
    { kind: 'select', options: autonomies }),
  row('runBudget', 'runs', 'Defaults for new crews', 'Default run budget (tokens)',
    'Token limit for each new run, kept under the crew’s own limit. Empty uses the crew’s limit, or 16,000 tokens.', { kind: 'number' }),
  row('crewBudget', 'runs', 'Defaults for new crews', 'Default crew budget (tokens)',
    'Token limit filled in for a new crew. Empty uses 16,000 tokens.', { kind: 'number' }),
  { id: 'fileApprovals', category: 'general', section: 'Approvals', label: 'File approvals', kind: 'info',
    description: 'Your crew’s autonomy setting controls when it asks before writing files.' },
  row('modelApproval', 'runs', 'Approvals', 'Ask before sending to a model',
    'Applies to new runs. File permissions stay separate. “Never” allows paid cloud calls without a prompt.',
    { kind: 'select', options: [['everyCall', 'Every call'], ['cloudOnly', 'Cloud only'], ['never', 'Never']] }),
  row('askCloud', 'runs', 'Cloud providers', 'Confirm cloud providers at launch',
    'Review recipients before starting a run. Cloud calls may be billed separately.',
    { kind: 'toggle' }),
  { id: 'local', category: 'privacy', section: 'What stays local', label: 'Runs, ledgers and transcripts', kind: 'info',
    description: 'Run history, spend records, approvals and diffs stay on this computer. Nothing is uploaded.' },
  { id: 'keys', category: 'privacy', section: 'What stays local', label: 'API keys', kind: 'info',
    description: 'Keys live in Windows Credential Manager. The app window never receives a saved key.' },
  { id: 'diagnostics', category: 'privacy', section: 'Diagnostics', label: 'Local reliability report', kind: 'diagnostics',
    description: 'Off by default. Counts sessions, shutdowns and reconnects, and stays on this device until you share it.' },
  { id: 'version', category: 'updates', section: 'Installed', label: 'Version', kind: 'version',
    description: 'The installed version. Updates arrive with the Windows installer.' },
  { id: 'about', category: 'about', section: 'RoleCrew AI', label: 'RoleCrew AI', kind: 'version',
    description: 'A local-first desktop workbench for AI crews, handoffs and approvals.' },
  { id: 'licenses', category: 'about', section: 'Licenses', label: 'Licenses and third-party notices', kind: 'info',
    description: 'Open-source licenses ship with the app in THIRD-PARTY-NOTICES. Provider logos stay with their owners; see the brand notice.' }
];

export const defaultSettings = { version: 1, startView: 'last', defaultWorkspace: '', confirmStop: true, density: 'comfortable',
  autonomy: 'approve-key-steps', runBudget: null, crewBudget: null, askCloud: true, modelApproval: 'cloudOnly', textSize: 100, codeFont: 'jetbrains' };

const pick = (value, allowed, fallback) => allowed.includes(value) ? value : fallback;
const whole = value => Number.isSafeInteger(value) && value > 0 ? value : null;
export function readSettings(text) {
  let value;
  try { value = JSON.parse(text); } catch { return { ...defaultSettings }; }
  if (value?.version !== 1) return { ...defaultSettings };
  const d = defaultSettings;
  return { version: 1,
    startView: pick(value.startView, startViews.map(item => item[0]), d.startView),
    defaultWorkspace: typeof value.defaultWorkspace === 'string' ? value.defaultWorkspace.slice(0, 260) : d.defaultWorkspace,
    confirmStop: typeof value.confirmStop === 'boolean' ? value.confirmStop : d.confirmStop,
    density: pick(value.density, ['comfortable', 'compact'], d.density),
    autonomy: pick(value.autonomy, autonomies.map(item => item[0]), d.autonomy),
    runBudget: whole(value.runBudget), crewBudget: whole(value.crewBudget),
    modelApproval: pick(value.modelApproval, ['everyCall', 'cloudOnly', 'never'], d.modelApproval),
    askCloud: typeof value.askCloud === 'boolean' ? value.askCloud : d.askCloud,
    textSize: pick(Number(value.textSize), textSizes, d.textSize), codeFont: pick(value.codeFont, Object.keys(codeFonts), d.codeFont) };
}

// "Where I left off" keeps the saved section; anything else opens that section.
export const startSection = (startView, saved) => startViews.some(([id]) => id === startView) && startView !== 'last' ? startView : saved;

// Every word must appear in the label, description, section or category name.
export function searchSettings(query) {
  const words = query.toLowerCase().split(/\s+/).filter(Boolean);
  const names = Object.fromEntries(categories.map(category => [category.id, category.label]));
  return settingDefs.filter(def => {
    const text = `${def.label} ${def.description} ${def.section} ${names[def.category]}`.toLowerCase();
    return words.every(word => text.includes(word));
  });
}

export const shortcutRows = (commands, label) =>
  commands.filter(command => command.keys).map(command => ({ id: command.id, label: command.title, keys: label(command) }));
