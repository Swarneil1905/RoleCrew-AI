import { singleCard } from './new-run-model.mjs';
import { memberRole } from '../conversation-model.mjs';

// Calendar weeks start on Monday, using the same local clock as Recent runs.
export function weekly(runs, now = new Date()) {
  const start = new Date(now);
  start.setHours(0, 0, 0, 0);
  start.setDate(start.getDate() - (start.getDay() + 6) % 7);
  const previous = new Date(start);
  previous.setDate(previous.getDate() - 7);
  const current = runs.filter(run => Date.parse(run.createdAt) >= start && Date.parse(run.createdAt) <= now);
  const prior = runs.filter(run => Date.parse(run.createdAt) >= previous && Date.parse(run.createdAt) < start);
  const overlaps = runs.some(run => Date.parse(run.createdAt) < start && Date.parse(run.updatedAt) >= start
    && (run.spentUsd == null || Number(run.spentUsd) !== 0));
  const unknown = overlaps || current.some(run => run.spentUsd == null || !Number.isFinite(Number(run.spentUsd)));
  const spend = unknown ? 'Unknown' : '$' + current.reduce((sum, run) => sum + Number(run.spentUsd), 0).toFixed(2);
  return { count: current.length, delta: current.length - prior.length, spend };
}

export function choices(cards, selected) {
  const byId = new Map([...cards, singleCard].map(card => [card.id, card]));
  const order = [...new Set(['bug-fix', '', selected, 'analyst-debate', ...byId.keys()])];
  return order.map(id => byId.get(id)).filter(Boolean).slice(0, 3);
}

export function previewRows({ goal, workspace, rows }) {
  return [['Goal', goal.trim()], ['Workspace', workspace || 'No folder'],
    ...rows.map(({ agent, model }) => [agent, model ? model.connectionId + ' · ' + model.modelId : 'Choose a model'])];
}

export function approvalText(workspace, card, policy = 'everyCall') {
  const writes = workspace && (!card.id || card.members.some(member => member.writer));
  if (policy === 'never') return writes ? 'Edits' : 'No model calls';
  return (policy === 'cloudOnly' ? 'Cloud calls' : 'Model calls') + (writes ? ' and edits' : '');
}

export const tile = name => /editor|draft-critic/.test(name) ? 'editor' : memberRole(null, name);
export const folderName = path => path.split(/[\\/]/).filter(Boolean).pop() || 'No folder';
export const capability = model => [model?.contextWindow && Math.round(model.contextWindow / 1000) + 'K',
  model?.supportsTools && 'Tools'].filter(Boolean).join(' · ');
export const strength = model => {
  const size = Number(model?.modelId.match(/(\d+(?:\.\d+)?)b\b/i)?.[1]);
  return size ? size < 7 ? 1 : size < 14 ? 2 : 3 : 0;
};
