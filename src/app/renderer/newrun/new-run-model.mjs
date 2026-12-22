import { loadCrew, cardMark } from '../crew/crew-model.mjs';
import { pickerValue } from '../crew/crew-fields.mjs';

export const SINGLE = '';
export const recentKey = 'rolecrew.workspaces.recent.v1';
const crewNames = { 'analyst-debate': 'Analyst debate', 'bug-fix': 'Bug fix', 'writer-critic': 'Writer + critic' };
export const crewName = id => crewNames[id] || id;

// A crew card from its saved file. A file that does not parse still gets a card, with no members, so it can be chosen and fixed.
export function crewCard(id, file, agentModels = {}, connections = []) {
  function saved(member) {
    const raw = Object.hasOwn(agentModels, member.agent) && agentModels[member.agent];
    if (!raw || raw === 'inherit') return pickerValue(member);
    const cut = raw.indexOf(':');
    const qualified = cut > 0 && connections.includes(raw.slice(0, cut));
    const connectionId = member.connection || (member.runtime === 'ollama' || !qualified ? 'ollama' : raw.slice(0, cut));
    return { connectionId, modelId: member.model || (qualified ? raw.slice(cut + 1) : raw) };
  }
  try {
    const data = loadCrew(file).toJS({ maxAliasCount: 0 });
    const members = [data.main, ...data.subagents].map((member, index) => ({
      agent: member.agent, main: index === 0, mark: cardMark(member), writer: member.access === 'write', value: saved(member),
      runtime: member.runtime }));
    return { id, name: crewName(id), description: typeof data.description === 'string' ? data.description : '',
      mode: data.mode, autonomy: data.autonomy, maxTokens: data.maxTokens || 16000, limit: data.maxTokens ?? null, members };
  } catch { return { id, name: crewName(id), description: '', mode: '', maxTokens: 16000, limit: null,
    members: [] }; }
}

// The Settings default run budget, kept under the crew file's own limit, which the core enforces as a ceiling.
export const defaultBudget = (card, runBudget) => runBudget
  ? { maxTokens: card.limit ? Math.min(runBudget, card.limit) : runBudget, maxUsd: '0' } : undefined;

// Editing the task or switching crews makes this an ordinary launch again.
export function launchBudget({ card, goal, workspace }, seed, runBudget) {
  if (seed.raiseBudgetFromRunId && seed.budget && card.id === seed.crew &&
      goal.trim() === seed.goal.trim() && workspace.trim() === seed.workspace.trim())
    return { budget: seed.budget, raiseBudgetFromRunId: seed.raiseBudgetFromRunId };
  return { budget: defaultBudget(card, runBudget) };
}

export const singleCard = { id: SINGLE, name: 'Single agent', description: 'One model works on the goal.', mode: 'one agent', maxTokens: 16000, limit: null,
  members: [{ agent: 'agent', main: true, mark: null, writer: false, value: null }] };

export function readRecent(storage) {
  try { const list = JSON.parse(storage.getItem(recentKey)); return Array.isArray(list) ? list.filter(item => typeof item === 'string').slice(0, 5) : []; }
  catch { return []; }
}
export const remember = (list, path) => [path, ...list.filter(item => item !== path)].slice(0, 5);

// The model each member will use: the user's pick, else the crew file's, else the run default.
export function effective(card, picked, fallback, models) {
  const find = value => value && models.find(m => !m.embeddingsOnly && m.enabled !== false
    && m.connectionId === value.connectionId && m.modelId === value.modelId);
  return card.members.map(member => {
    const value = picked[member.agent] || member.value;
    return { ...member, picked: !!picked[member.agent], value, model: find(value) || (value ? null : fallback) };
  });
}

// shortcut: a run's real token use is unknown before it starts. Assume the crew's token cap, split evenly, 3 parts input to 1 part output,
// and show 0.5x to 2x of that. Replace when the core can estimate a plan.
// A CLI member (Codex, or another ACP agent) runs on its own account, so it adds nothing to the API estimate.
// A CLI agent sends its data to its own provider and is billed by its own account, whatever model its row falls back to.
// Codex is OpenAI's. An ACP agent could be anyone's. Own-property lookup, so a runtime of "constructor" in a crew file matches nothing.
const cliAgents = new Map([['codex', { provider: 'OpenAI', billing: 'Billed by OpenAI' }],
  ['acp', { provider: 'the ACP agent’s provider', billing: 'Billed by its CLI account' }]]);
const cli = row => cliAgents.get(row.runtime);
const lowEstimate = (model, tokens) => {
  const input = Number(model.inputPerMillion), output = Number(model.outputPerMillion);
  if ([model.inputPerMillion, model.outputPerMillion].some(price => price == null || price === '') || Number.isNaN(input + output)) return null;
  return tokens * (0.75 * input + 0.25 * output) / 1e6 * 0.5;
};
export function costRange(rows, maxTokens) {
  const cloud = rows.filter(row => row.model && row.model.location !== 'local' && !cli(row));
  if (!cloud.length) return { kind: rows.some(cli) ? 'account' : 'local' };
  let low = 0;
  for (const row of cloud) {
    const part = lowEstimate(row.model, maxTokens / rows.length);
    if (part === null) return { kind: 'unknown' };
    low += part;
  }
  return { kind: 'range', low, high: low * 4 };
}
export const money = value => value < 0.01 ? '<$0.01' : '$' + value.toFixed(2);

export const agentKind = row => (row.main ? 'Main agent' : 'Subagent') + ' · ' + (row.writer ? 'writes' : 'read only');

// One row's share of the footer estimate: the crew's tokens split evenly across its members.
export function agentCost(row, maxTokens, count) {
  if (cli(row)) return cli(row).billing;
  if (!row.model) return '';
  if (row.model.location === 'local') return 'Free, local';
  const low = lowEstimate(row.model, maxTokens / count);
  return low === null ? 'Price unknown' : `${money(low)} to ${money(low * 4)}`;
}

const usesKey = row => !cli(row) && row.model && row.model.location !== 'local';
export function recipients(rows, providers) {
  const names = new Map(providers.map(p => [p.id, p.name]));
  return [...new Set(rows.flatMap(r => cli(r) ? [cli(r).provider]
    : usesKey(r) ? [names.get(r.model.connectionId) || r.model.provider] : []))];
}

// The footer's sentence on where the data goes and whose key pays for it. With only CLI agents, the cost sentence before it already says
// they bill their own accounts.
export function dataNote(rows, to) {
  if (!to.length) return 'Runs on this computer. Nothing is sent.';
  const key = rows.some(usesKey), accounts = rows.some(cli);
  return `Sent to ${to.join(', ')}.` + (key ? (accounts
    ? ' API models are billed to your key and CLI agents to their own accounts.' : ' Billed to your key.') : '');
}

export const modeLabel = mode => new Map([['delegation', 'Delegation'], ['huddle', 'Huddle'], ['one agent', 'Direct']]).get(mode) || '';

// One approval per run before data leaves this computer, unless the owner turned the setting off.
export function cloudApproval(to, askCloud, approved = []) {
  const names = to.length > 1 ? to.slice(0, -1).join(', ') + ' and ' + to.at(-1) : to[0];
  return { required: !!askCloud && to.some(name => !approved.includes(name)), text: to.length ? 'Send this run’s data to ' + names : '' };
}

// Members whose model cannot be used: the model is unknown, or its provider is not set up.
export function blockers(rows, providers, fallback, needsFiles = true, delegates = false) {
  const ready = new Set(providers.filter(p => p.configured).map(p => p.id));
  const issues = [];
  for (const row of rows) {
    if (!row.value && !fallback) issues.push({ agent: row.agent, text: 'Choose a model for ' + row.agent + '.' });
    else if (row.value && !ready.has(row.value.connectionId))
      issues.push({ agent: row.agent, provider: row.value.connectionId, text: row.agent + ' uses a provider that is not set up.' });
    else if (row.value && !row.model)
      issues.push({ agent: row.agent, text: row.value.modelId + ' is not available. Choose another model for ' + row.agent + '.' });
    else {
      // QA-03: every agent reads the workspace through tools. Unknown support does not block; a CLI agent brings its own tools.
      const model = row.value ? row.model : fallback;
      if (!needsFiles && delegates && row.main && model?.supportsTools === false && !cli(row))
        issues.push({ agent: row.agent, text: 'Choose a model with tools so the lead can delegate work.' });
      if (needsFiles && model?.supportsTools === false && !cli(row))
        issues.push({ agent: row.agent,
          text: `${model.name || model.modelId} cannot use tools, so ${row.agent} could not read the workspace. Pick a model with the Tools badge.` });
    }
  }
  return issues;
}

// The model New run starts with: a local one that can call tools, else any local one, so a fresh install runs without a key.
export function defaultModel(models) {
  const local = models.filter(m => m.connectionId === 'ollama' && m.location !== 'cloud' && m.enabled !== false && !m.embeddingsOnly);
  return local.find(m => m.supportsTools === true) || local[0] || null;
}

export function startParams({ card, rows, fallback, goal, workspace, rounds, budget }) {
  const lead = rows.find(row => row.main)?.model || fallback;
  // Pin all displayed models. A saved crew or its agents may change while the draft is open.
  const overrides = rows.filter(row => card.id && !cli(row))
    .map(row => ({ agentId: row.agent, connectionId: row.model.connectionId, model: row.model.modelId }));
  return { crewId: `${lead.connectionId}:${lead.modelId}`, ...(card.id && { crewFile: card.id }), workspaceId: workspace.trim() || 'rolecrew:text-only',
    goal: goal.trim(), connectionId: lead.connectionId, model: lead.modelId, ...(overrides.length && { overrides }), ...(rounds && { maxRounds: rounds }),
    ...(budget && { budget }) };
}

// Prepare on each Start run click. A failed launch or a core restart invalidates a previous grant.
export async function submitRun(client, draft) {
  const params = { ...startParams(draft), modelApproval: draft.modelApproval };
  if (draft.raiseBudgetFromRunId) {
    const choice = await client.request('runs.prepareBudgetIncrease', { runId: draft.raiseBudgetFromRunId });
    params.budgetIncreaseId = choice.increaseId;
  }
  return client.request('runs.start', params);
}

// QA-09: the folder's parent, short enough for a card. The card's title already names the folder itself.
// The renderer is not told the home folder; on Windows and macOS it is the first folder under Users, on Linux under home.
const homeOf = path => /^([a-z]:[\\/]users[\\/][^\\/]+|\/(?:users|home)\/[^/]+)/i.exec(path)?.[1] || '';
export function shortPath(path, home = homeOf(path)) {
  const sep = path.includes('\\') ? '\\' : '/';
  const parts = path.split(/[\\/]/).filter(Boolean);
  const homeParts = home ? home.split(/[\\/]/).filter(Boolean) : [];
  const underHome = homeParts.length && homeParts.every((part, i) => parts[i]?.toLowerCase() === part.toLowerCase());
  const root = underHome ? '~' : sep === '/' ? '' : parts[0];
  const rest = parts.slice(underHome ? homeParts.length : sep === '/' ? 0 : 1, -1);
  if (!rest.length) return root + sep;
  return root + sep + (rest.length > 1 ? '…' + sep : '') + rest.at(-1);
}

// What New run says about the chosen folder, from workspaces.open. Undefined means the check is still running.
export function folderNote(status) {
  if (!status) return { kind: 'checking', text: 'Checking the folder…', ready: false };
  // QA-14: a missing folder says so; any other failure (a slow check, a lost connection) can be tried again.
  if (status.error) return /does not exist|no longer exists/i.test(status.error)
    ? { kind: 'error', text: status.error, ready: false, retry: false }
    : { kind: 'error', text: /timed out/i.test(status.error) ? 'Couldn’t check this folder in time.' : status.error, ready: false, retry: true };
  if (status.isRepository !== false) return { kind: 'repo', text: '', ready: true };
  // QA-10: a plain folder runs on a private copy, so it can start; the note says how its changes come back.
  const copy = 'The crew works on a private copy. Accept copies its changes back and keeps a backup of each file it replaces.';
  if (status.nestedRepository) {
    const name = status.nestedRepository.split(/[\\/]/).filter(Boolean).pop();
    return { kind: 'nested', nested: status.nestedRepository, ready: true, text: `Not a git repository, but “${name}” inside it is one.` };
  }
  return { kind: 'plain', ready: true, text: 'Not a git repository. ' + copy };
}

const title = name => { const words = String(name).replace(/[_-]+/g, ' '); return words.charAt(0).toUpperCase() + words.slice(1); };
const list = names => names.length > 1 ? names.slice(0, -1).join(', ') + ' and ' + names.at(-1) : names[0];

// QA-09: a crew file without a description is described by its agents: who writes, who reads.
export function describeCrew(card) {
  if (card.description) return card.description;
  const writers = card.members.filter(m => m.writer).map(m => title(m.agent)), readers = card.members.filter(m => !m.writer).map(m => title(m.agent));
  return [writers.length && `${list(writers)} ${writers.length > 1 ? 'write' : 'writes'}.`,
    readers.length && `${list(readers)} ${readers.length > 1 ? 'read' : 'reads'}.`].filter(Boolean).join(' ');
}

// QA-09: each agent row shows the model it will use. One with no model of its own shows the run default, marked so.
export function rowValue(row, fallback) {
  if (row.value) return { value: row.value, isDefault: false };
  return fallback ? { value: { connectionId: fallback.connectionId, modelId: fallback.modelId }, isDefault: true } : { value: null, isDefault: false };
}

// One line under Agents in this run naming who uses the run default, instead of a marker squeezed into every row.
export function defaultNote(rows, fallback) {
  const named = rows.filter(row => rowValue(row, fallback).isDefault && !row.picked).map(row => row.agent);
  if (!named.length || !fallback) return '';
  const who = named.length === rows.length ? 'Every agent uses' : `${list(named)} ${named.length > 1 ? 'use' : 'uses'}`;
  return `${who} ${fallback.name || fallback.modelId}, the run default. Pick a model in a row to change it for this run.`;
}

// The short word on a folder card for what the check found.
export function folderBadge(status) {
  const note = folderNote(status);
  if (note.kind === 'repo') return status.branch || 'No commits yet';
  if (note.kind === 'checking') return 'Checking…';
  if (note.kind === 'error') return note.retry ? 'Couldn’t check' : 'Not found';
  return 'Plain folder';
}
