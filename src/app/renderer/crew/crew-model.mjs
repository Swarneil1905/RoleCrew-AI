import { Document, isMap, isSeq, parseDocument } from 'yaml';

export const identifier = /^[a-z0-9][a-z0-9-]{0,63}$/;
// A new crew starts from the Settings defaults for autonomy and crew budget.
export const newCrew = ({ autonomy, crewBudget } = {}) => new Document({ name: '', mode: 'delegation', ...(autonomy && { autonomy }),
  maxTokens: crewBudget || 16000, main: { agent: '', access: 'write' }, subagents: [] });

// Parses a saved crew file into a YAML Document. The Document stays the source of truth; every edit goes through it.
export function loadCrew(file) {
  const doc = parseDocument(file.yaml, { uniqueKeys: true });
  if (doc.errors.length) throw new Error(doc.errors[0].message);
  const main = doc.get('main');
  const workers = doc.get('subagents');
  if (!isMap(main) || !isSeq(workers) || !workers.items.every(isMap) ||
      [main, ...workers.items].some(member => typeof member.get('agent') !== 'string'))
    throw new Error('This crew file needs a main agent and a list of subagents.');
  const value = doc.toJS({ maxAliasCount: 0 });
  if (typeof value.name !== 'string' || typeof value.mode !== 'string' ||
      (value.autonomy != null && typeof value.autonomy !== 'string') ||
      (value.completionAgent != null && typeof value.completionAgent !== 'string') ||
      (value.maxTokens != null && !Number.isSafeInteger(value.maxTokens)) ||
      [value.main, ...value.subagents].some(member =>
        ['access', 'worktree', 'runtime', 'instructions'].some(key => member[key] != null && typeof member[key] !== 'string')))
    throw new Error('Check the field types in the crew YAML before opening it.');
  return doc;
}

const runtimeNames = { ollama: 'Ollama', model: 'Cloud model', acp: 'ACP', codex: 'Codex' };

// The provider mark for a card: the member's connection, else the runtime's own product, else the default Ollama.
export function cardMark(member) {
  if (member.runtime === 'codex') return 'codex';
  if (member.runtime === 'model' && member.connection) return member.connection;
  return member.runtime === 'acp' ? null : 'ollama';
}

export function cardFor(member, isMain) {
  const runtime = runtimeNames[member.runtime || 'ollama'] || member.runtime;
  const writer = member.access === 'write';
  return { agent: member.agent, isMain, mark: cardMark(member), runtime,
    subtitle: [member.model, runtime].filter(Boolean).join(' · ') + (isMain ? ' · main agent' : ''),
    badges: [writer ? 'writes' : 'read only', 'worktree ' + (member.worktree || 'main')] };
}

// What flows along each edge. shortcut: no roles exist in the crew YAML yet, so a read-only member named like a reviewer reviews the diff.
// Replace when roles land.
export function edgeLabel(mode, member) {
  if (mode === 'huddle') return 'takes turns';
  if (member.access === 'write') return 'delegates';
  return /review/.test(member.agent) ? 'reviews diff' : 'delegates research';
}

// Canvas zoom moves in 10% steps between 50% and 200%.
export const zoomBy = (scale, direction) => Math.min(2, Math.max(0.5, Math.round(scale * 10 + direction) / 10));

// Fit centres the crew in the canvas, shrinking it to fit but never past 100%.
export function fitView(content, box) {
  const scale = Math.min(1, box.width / content.width, box.height / content.height);
  return { x: Math.round((box.width - content.width * scale) / 2), y: Math.round((box.height - content.height * scale) / 2), scale };
}

export function rulesText(data) {
  const stop = data.mode === 'huddle' ? `Stop after ${data.maxRounds ?? 1} ${(data.maxRounds ?? 1) === 1 ? 'round' : 'rounds'}` : 'Stop when the lead is done';
  const budget = data.maxTokens ? ` or ${Number(data.maxTokens).toLocaleString('en-US')} tokens, whichever comes first` : '';
  return `One writer per worktree. Reviewer must run checks before it can approve. ${stop}${budget}.`;
}
