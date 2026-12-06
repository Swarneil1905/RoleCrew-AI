import { providerCatalog } from '../models/models-model.mjs';

// The path an issue points at, without the leading slash: "main/budgetUsd", "subagents/0/access" or "maxRounds".
export const issueKey = issue => issue.path.replace(/^\//, '');

// The issues for one field of one member (path ['main'] or ['subagents', i]) or of the crew (path []).
export const fieldIssues = (issues, path, field) => issues.filter(issue => issueKey(issue) === [...path, field].join('/'));

// The agent an issue is about, so the summary can jump to it. Crew-level issues have none.
export function issueAgent(issue, data) {
  const [part, index] = issueKey(issue).split('/');
  return part === 'main' ? data.main.agent : part === 'subagents' ? data.subagents[Number(index)]?.agent : null;
}

export const providersFor = connections => providerCatalog.map(provider => {
  const connection = connections.find(item => item.connectionId === provider.id);
  return { id: provider.id, name: provider.name, configured: !!connection && (provider.location === 'local' || connection.credentialStored) };
});

// The model a member points at: Ollama members use the seeded connection.
export const pickerValue = member => member.model
  ? { connectionId: member.connection || (member.runtime === 'model' ? '' : 'ollama'), modelId: member.model } : null;

// What choosing a model writes into the member. undefined removes the key.
export const modelPatch = model => model.connectionId === 'ollama'
  ? { runtime: 'ollama', connection: undefined, model: model.modelId }
  : { runtime: 'model', connection: model.connectionId, model: model.modelId };

// A blank box removes the key; anything else must be a number or the edit is ignored.
export function numberValue(text, integer = false) {
  if (text.trim() === '') return undefined;
  const value = Number(text);
  return Number.isFinite(value) && value >= 0 && (!integer || Number.isInteger(value)) ? value : null;
}

export const checksFromText = text => text.split('\n').map(line => line.trim()).filter(Boolean);
