// Retain recent commands per agent. Each stored event is already bounded and scrubbed by the core.
export class AgentOutput {
  records = new Map();
  trimmed = new Set();
  running = new Map();
  begin(agent, turn, id, name) {
    if (!this.records.has(agent)) this.records.set(agent, []);
    this.running.set(JSON.stringify([agent, turn, id]), { agent, turn, name });
  }
  finish(agent, turn, id) { this.running.delete(JSON.stringify([agent, turn, id])); }
  interrupt(turn) {
    for (const [key, call] of this.running) if (!turn || call.turn === turn) this.running.delete(key);
  }
  constructor(limit = 32) { this.limit = limit; }
  record(agent, text) {
    const entries = this.records.get(agent) || [];
    // Plain text only, including when an application prints terminal control sequences.
    const clean = text.replace(/\x1b\][^\x07\x1b]*(?:\x07|\x1b\\)/g, '')
      .replace(/\x1b\[[0-?]*[ -/]*[@-~]/g, '').replace(/\r\n?/g, '\n')
      .replace(/[\x00-\x08\x0b\x0c\x0e-\x1f\x7f-\x9f]/g, '');
    if (entries.length >= this.limit) { entries.shift(); this.trimmed.add(agent); }
    entries.push(clean);
    this.records.set(agent, entries);
  }
  read(agent) { return (this.records.get(agent) || []).join('\n'); }
}

export function findLines(text, query) {
  const needle = query.toLowerCase();
  return text.split('\n').filter(line => line.toLowerCase().includes(needle));
}
