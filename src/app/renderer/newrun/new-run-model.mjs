import { loadCrew, cardMark } from '../crew/crew-model.mjs';
import { pickerValue } from '../crew/crew-fields.mjs';

export const SINGLE = '';
export const recentKey = 'rolecrew.workspaces.recent.v1';
const crewNames = { 'analyst-debate': 'Analyst debate', 'bug-fix': 'Bug fix', 'writer-critic': 'Writer + critic' };
export const crewName = id => crewNames[id] || id;

// A crew card from its saved file. A file that does not parse still gets a card, with no members, so it can be chosen and fixed.
export function crewCard(id, file) {
  try {
    const data = loadCrew(file).toJS({ maxAliasCount: 0 });
    const members = [data.main, ...data.subagents].map((member, index) => ({
      agent: member.agent, main: index === 0, mark: cardMark(member), writer: member.access === 'write', value: pickerValue(member) }));
    return { id, name: crewName(id), mode: data.mode, maxTokens: data.maxTokens || 16000, limit: data.maxTokens ?? null, members };
  } catch { return { id, name: crewName(id), mode: '', maxTokens: 16000, limit: null, members: [] }; }
}

// The Settings default run budget, kept under the crew file's own limit, which the core enforces as a ceiling.
export const defaultBudget = (card, runBudget) => runBudget
  ? { maxTokens: card.limit ? Math.min(runBudget, card.limit) : runBudget, maxUsd: '0' } : undefined;

export const singleCard = { id: SINGLE, name: 'Single agent', mode: 'one agent', maxTokens: 16000, limit: null,
  members: [{ agent: 'agent', main: true, mark: null, writer: false, value: null }] };

export function readRecent(storage) {
  try { const list = JSON.parse(storage.getItem(recentKey)); return Array.isArray(list) ? list.filter(item => typeof item === 'string').slice(0, 5) : []; }
  catch { return []; }
}
export const remember = (list, path) => [path, ...list.filter(item => item !== path)].slice(0, 5);

// The model each member will use: the user's pick, else the crew file's, else the run default.
export function effective(card, picked, fallback, models) {
  const find = value => value && models.find(m => m.connectionId === value.connectionId && m.modelId === value.modelId);
  return card.members.map(member => {
    const value = picked[member.agent] || member.value;
    return { ...member, picked: !!picked[member.agent], value, model: find(value) || (value ? null : fallback) };
  });
}

// shortcut: a run's real token use is unknown before it starts. Assume the crew's token cap, split evenly, 3 parts input to 1 part output,
// and show 0.5x to 2x of that. Replace when the core can estimate a plan.
export function costRange(rows, maxTokens) {
  const cloud = rows.filter(row => row.model && row.model.location !== 'local');
  if (!cloud.length) return { kind: 'local' };
  let low = 0;
  for (const row of cloud) {
    const input = Number(row.model.inputPerMillion), output = Number(row.model.outputPerMillion);
    if (row.model.inputPerMillion == null || row.model.outputPerMillion == null || Number.isNaN(input + output)) return { kind: 'unknown' };
    low += (maxTokens / rows.length) * (0.75 * input + 0.25 * output) / 1e6 * 0.5;
  }
  return { kind: 'range', low, high: low * 4 };
}
export const money = value => value < 0.01 ? '<$0.01' : '$' + value.toFixed(2);

export function recipients(rows, providers) {
  const names = new Map(providers.map(p => [p.id, p.name]));
  return [...new Set(rows.filter(r => r.model && r.model.location !== 'local').map(r => names.get(r.model.connectionId) || r.model.provider))];
}

// One approval per run before data leaves this computer, unless the owner turned the setting off.
export function cloudApproval(to, askCloud, approved = []) {
  const names = to.length > 1 ? to.slice(0, -1).join(', ') + ' and ' + to.at(-1) : to[0];
  return { required: !!askCloud && to.some(name => !approved.includes(name)), text: to.length ? 'Send this run’s data to ' + names : '' };
}

// Members whose model cannot be used: the model is unknown, or its provider is not set up.
export function blockers(rows, providers, fallback) {
  const ready = new Set(providers.filter(p => p.configured).map(p => p.id));
  const issues = [];
  for (const row of rows) {
    if (!row.value && !fallback) issues.push({ agent: row.agent, text: 'Choose a model for ' + row.agent + '.' });
    else if (row.value && !ready.has(row.value.connectionId))
      issues.push({ agent: row.agent, provider: row.value.connectionId, text: row.agent + ' uses a provider that is not set up.' });
    else if (row.value && !row.model)
      issues.push({ agent: row.agent, text: row.value.modelId + ' is not available. Choose another model for ' + row.agent + '.' });
  }
  return issues;
}

export function startParams({ card, rows, fallback, goal, workspace, picked, rounds, budget }) {
  const lead = rows.find(row => row.main)?.model || fallback;
  const overrides = rows.filter(row => picked[row.agent])
    .map(row => ({ agentId: row.agent, connectionId: picked[row.agent].connectionId, model: picked[row.agent].modelId }));
  return { crewId: `${lead.connectionId}:${lead.modelId}`, ...(card.id && { crewFile: card.id }), workspaceId: workspace.trim(),
    goal: goal.trim(), connectionId: lead.connectionId, model: lead.modelId, ...(overrides.length && { overrides }), ...(rounds && { maxRounds: rounds }),
    ...(budget && { budget }) };
}
