import { crewCard } from '../newrun/new-run-model.mjs';
import { roleOf } from './crew-model.mjs';

const starters = ['bug-fix', 'analyst-debate', 'writer-critic'];
const rank = id => starters.includes(id) ? starters.indexOf(id) : starters.length;
export function boardList(files) {
  return files.map(file => {
    const { id, name, mode, members } = crewCard(file.crewId, file);
    const title = name === id ? id.charAt(0).toUpperCase() + id.slice(1).replaceAll('-', ' ') : name;
    const detail = members.length ? (mode === 'huddle' ? 'Huddle' : 'Delegation') + ' · ' + members.length + ' agents' : 'Check crew file';
    return { id, name: members.length ? title : id, detail };
  }).sort((a, b) => rank(a.id) - rank(b.id));
}

const roles = {
  review: ['Reviewer', 'reviewer', 'review', 'Sends patches'],
  critique: ['Challenger', 'skeptic', 'challenges', 'Hears challenges'],
  write: ['Writer', 'author', 'writing', 'Writes drafts'],
  analysis: ['Analyst', 'analyst', 'analysis', 'Shares analysis'],
  research: ['Researcher', 'agent', 'research', 'Shares research']
};

export function nodesFor(data, fallback, agentModels = {}, connections = []) {
  return [data.main, ...data.subagents].map((member, index) => {
    const [title, role, label, connection] = roles[roleOf(member)] || ['Agent', 'agent', 'tasks', 'Shares tasks'];
    const type = index ? title : 'Lead';
    const value = Object.hasOwn(agentModels, member.agent) ? agentModels[member.agent] : null;
    const cut = value?.indexOf(':');
    const inherited = cut > 0 && connections.includes(value.slice(0, cut)) ? value.slice(cut + 1) : value;
    const model = ['acp', 'codex'].includes(member.runtime) ? member.runtime
      : member.model || (inherited && inherited !== 'inherit' ? inherited : fallback);
    const tags = [model, member.access === 'write' ? 'writes files' : 'read only'].filter(Boolean);
    return { name: member.agent, type, role, label, connection, tags, model, member, body: member.instructions || type };
  });
}

// crews.test returns the members only after all turns finish. The cursor replays that response, never a live turn.
export function playback(nodes, result, step) {
  const names = new Map(nodes.map(n => [n.name, n.type]));
  const steps = ['Setup', ...(result || [...names.keys()]).map(id => names.get(id) || id), 'Passed'];
  return { steps, current: result?.[step - 1], ready: result?.slice(0, step) || [] };
}

export function ownerFor(autonomy) {
  if (autonomy === 'watch-only')
    return { name: 'You', type: 'Observer', role: 'you', body: 'Follows the crew’s progress.', connection: 'Shares progress', label: 'progress' };
  const body = autonomy === 'approve-everything' ? 'Approves file edits and commands.' : 'Approves the first edit and commands.';
  return { name: 'You', type: 'Approver', role: 'you', body, connection: 'Asks for approval', label: 'approvals' };
}

export function geometry(count) {
  const height = 640 + Math.max(0, count - 2) * 258;
  const offset = (height - 640) / 2;
  const workers = Array.from({ length: count }, (_, i) => ({ left: 598, width: 190, top: count === 1 ? 232 : 126 + 258 * i }));
  const cards = [{ left: 28, width: 168, top: 262 + offset }, { left: 290, width: 216, top: 232 + offset }, ...workers];
  return { cards, height };
}
