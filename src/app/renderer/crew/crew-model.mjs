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
        ['access', 'worktree', 'runtime', 'instructions', 'model', 'connection'].some(key => member[key] != null && typeof member[key] !== 'string')))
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

// QA-11: a card shows the model and access only. The worktree chip is for a writer, since readers never get a branch. An agent with no model
// of its own runs on the crew default, so the card names it and says so.
export function cardFor(member, isMain, fallback = '') {
  const runtime = runtimeNames[member.runtime || 'ollama'] || member.runtime;
  const writer = member.access === 'write';
  const model = member.model || (fallback && fallback + ' · crew default');
  return { agent: member.agent, isMain, mark: cardMark(member), runtime,
    subtitle: [model, runtime].filter(Boolean).join(' · ') + (isMain ? ' · main agent' : ''),
    badges: writer ? ['writes', 'worktree ' + (member.worktree || 'main')] : ['read only'] };
}

// QA-11: an agent's role, from its name, else from the first words of its instructions. Crew files have no role field.
const roles = [['critique', /critic|critique|skeptic|devil/], ['review', /review|check|verif|\bqa\b|approve/],
  ['research', /research|investigat|source|find\b|reader/], ['analysis', /analy/], ['write', /writ|author|draft|editor|coder|fix/]];
export function roleOf(member) {
  const by = text => roles.find(([, pattern]) => pattern.test(text))?.[0];
  return by(String(member.agent).toLowerCase()) || by(String(member.instructions || '').toLowerCase().slice(0, 120)) || '';
}

// What flows along each edge, by the subagent's role: the work it is handed in delegation, or what it adds on its turn in a huddle.
const delegated = { research: 'delegates research', review: 'reviews diff', critique: 'critiques draft', write: 'delegates writing',
  analysis: 'delegates analysis' };
const turns = { research: 'researches', review: 'reviews', critique: 'critiques', write: 'writes', analysis: 'analyses' };
export function edgeLabel(mode, member) {
  const role = roleOf(member);
  return mode === 'huddle' ? turns[role] || 'takes turns' : delegated[role] || 'delegates a task';
}

// QA-11: each label sits on its own edge just above its subagent's card, so labels are as far apart as the cards and never cover one.
// A label is capped narrower than a card plus the gap between cards (11rem + 1rem), and is ellipsised in CSS past that.
export const LABEL_MAX = 150;
export function edgeLayout(lead, cards) {
  return cards.map(card => ({ d: curve({ x: lead.x, y: lead.bottom }, { x: card.x, y: card.top }).d, label: { x: card.x, y: card.top - 18 } }));
}

// Canvas zoom moves in 10% steps between 50% and 200%.
export const zoomBy = (scale, direction) => Math.min(2, Math.max(0.5, Math.round(scale * 10 + direction) / 10));

// Fit centres the crew in the canvas, shrinking it to fit but never past 100%.
export function fitView(content, box) {
  const scale = Math.min(1, box.width / content.width, box.height / content.height);
  return { x: Math.round((box.width - content.width * scale) / 2), y: Math.round((box.height - content.height * scale) / 2), scale };
}

// A crew wider than the canvas opens centred on its main agent instead of starting at the stage's left edge (QA-15).
export const needsFit = (content, box) => content.width > box.width;

// An edge leaves the bottom of one card and enters the top of the next on a smooth S-curve. mid is where its label sits.
export function curve(from, to) {
  const bend = Math.round((from.y + to.y) / 2);
  return { d: `M ${from.x} ${from.y} C ${from.x} ${bend}, ${to.x} ${bend}, ${to.x} ${to.y}`, mid: { x: Math.round((from.x + to.x) / 2), y: bend } };
}

// How an agent runs, as one word for the library: a cloud model is API, Ollama is Local, Codex or another ACP agent is CLI.
export const runtimeChip = member => member.runtime === 'model' ? 'API' : member.runtime === 'codex' || member.runtime === 'acp' ? 'CLI' : 'Local';

// What a library row shows. An agent in the crew uses its member. Any other uses the model line in its agent file, which names a model
// with or without its connection ("ollama:qwen3:14b"), as a run reads it. A bare model gets a mark only when one connection offers it,
// and a model no connection offers shows as text, so the row never guesses a provider.
export function libraryRow(member, fileModel, models) {
  if (member) return { mark: cardMark(member), chip: runtimeChip(member), model: member.model || '' };
  const want = fileModel && fileModel !== 'inherit' ? fileModel : '';
  const cut = want.indexOf(':'), prefixed = cut > 0 && models.find(m => m.connectionId === want.slice(0, cut));
  const offers = models.filter(m => m.modelId === want);
  const found = prefixed || (offers.length === 1 ? offers[0] : null);
  return { mark: found ? found.connectionId : null, chip: found ? (found.location === 'local' ? 'Local' : 'API') : '', model: want };
}

// The strip above the canvas: how the agents work together, who may write, and the run limit.
export function crewSummary(data) {
  const lead = data.main?.agent || 'the main agent';
  const writers = [data.main, ...data.subagents].filter(member => member?.agent && member.access === 'write').map(member => member.agent);
  const budget = [data.budgetUsd && '$' + Number(data.budgetUsd).toFixed(2), data.maxTokens && Number(data.maxTokens).toLocaleString('en-US') + ' tokens']
    .filter(Boolean).join(' or ');
  return [data.mode === 'huddle' ? 'Huddle: agents take turns on one thread.' : `Delegation: ${lead} decides who works next and hands off tasks.`,
    writers.length === 0 ? 'No writer yet' : writers.length === 1 ? 'One writer: ' + writers[0] : 'Writers: ' + writers.join(', '),
    ...budget ? ['Run budget ' + budget] : []];
}

export function rulesText(data) {
  const stop = data.mode === 'huddle' ? `Stop after ${data.maxRounds ?? 1} ${(data.maxRounds ?? 1) === 1 ? 'round' : 'rounds'}` : 'Stop when the lead is done';
  const budget = data.maxTokens ? ` or ${Number(data.maxTokens).toLocaleString('en-US')} tokens, whichever comes first` : '';
  return `One writer per worktree. Reviewer must run checks before it can approve. ${stop}${budget}.`;
}
