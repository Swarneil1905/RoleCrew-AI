export const ENDED = new Set(['completed', 'failed', 'cancelled']);

// Recipient values are 'all' or an agent id. The first agent is the lead.
export function recipients(agents) {
  return [{ value: 'all', label: 'Everyone' }, ...agents.map((agent, index) => ({
    value: agent.agentId, label: index === 0 ? `Lead · ${agent.name}` : agent.name }))];
}

// The main agent is addressed unless the owner picks someone else.
export const recipientModel = (agents, target) => target === 'all' ? null : agents.find(agent => agent.agentId === target)?.model || null;
export const defaultRecipient = agents => agents[0]?.agentId ?? 'all';

export function hintFor(value, agents) {
  if (value === 'all') return 'Everyone reads this before their next step.';
  const index = agents.findIndex(agent => agent.agentId === value);
  if (index < 0) return 'Pick who should read this.';
  return `${index === 0 ? 'Lead' : agents[index].name} reads this before its next step.`;
}

export const postParams = (runId, value, text) => ({ runId, to: value === 'all' ? 'all' : [value], text: text.trim() });

// Enter sends; Shift+Enter and IME composition keep their normal behaviour.
export const sendsOnKey = event => event.key === 'Enter' && !event.shiftKey && !event.isComposing;

export const reconcileActions = [
  { action: 'resume', label: 'Resume', detail: 'Keep the changes and continue.' },
  { action: 'discard_changes', label: 'Discard changes', detail: 'Run the interrupted step again.' },
  { action: 'stop', label: 'Stop', detail: 'End the run and keep its record.' },
];

export function inFlight(agents) {
  const writers = agents.filter(agent => agent.writes).map(agent => agent.name);
  return writers.length ? `${writers.join(', ')} may have been changing files.` : 'A step was running when the core stopped.';
}
