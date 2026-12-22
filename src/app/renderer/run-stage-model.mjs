import { agentNames } from './names.mjs';
import { agentState } from './sidebar-model.mjs';

const inactive = new Set(['cancelled', 'failed', 'paused', 'completed', 'needs_reconciliation']);
const busy = state => ['thinking', 'working', 'waiting'].includes(state);

// Fold committed events once, inside ThreadHistory's sequence guard. The sender of turn.started can be the system.
export class RunStage {
  states = new Map();
  turnAgents = new Map();
  selections = 0;
  continued = 0;
  delegated = new Map();
  checked = new Set();
  reads = 0;
  tests = 0;

  // Match RunSummaries. Failed attempts and tool follow-ups do not consume a speaking position.
  failed = new Set();
  get turns() { return Math.max(this.turnAgents.size - (this.selections ? this.failed.size : 0) - this.continued, this.selections); }

  append({ type, payload: p, actor }) {
    const agent = p.agentId ?? this.turnAgents.get(p.turnId) ?? actor.id;
    switch (type) {
      case 'rolecrew.agent.state_changed':
        this.states.set(p.agentId, p.state);
        break;
      case 'rolecrew.handoff.started':
        this.delegated.set(p.handoffId, p);
        this.checked.delete(p.toAgent);
        this.states.set(p.toAgent, 'working');
        break;
      case 'rolecrew.handoff.completed': {
        const target = this.delegated.get(p.handoffId)?.toAgent;
        this.delegated.delete(p.handoffId);
        if (target) {
          this.states.set(target, agentState(p.status).icon);
          if (p.status === 'completed') this.checked.add(target);
        }
        break;
      }
      case 'rolecrew.huddle.speaker_selected':
        this.selections++;
        this.speaker = p.agentId;
        break;
      case 'rolecrew.huddle.continued':
        this.continued++;
        this.speaker = p.agentId;
        break;
      case 'turn.started':
        this.failed.delete(p.turnId);
        this.turnAgents.set(p.turnId, agent);
        this.states.set(agent, 'thinking');
        this.checked.delete(agent);
        break;
      case 'message.started':
      case 'tool.started':
        if (agent) this.states.set(agent, 'working');
        break;
      case 'tool.completed':
        if (p.ok && /^(read_file|read|view)$/i.test(p.name)) this.reads++;
        if (typeof p.ok === 'boolean' && /^(run_tests?|test)$/i.test(p.name)) this.tests++;
        break;
      case 'turn.completed':
      case 'turn.interrupted':
        if (p.stopReason === 'failed' && this.turnAgents.has(p.turnId)) this.failed.add(p.turnId);
        if (agent) {
          const outcome = ['failed', 'cancelled'].includes(p.stopReason) ? p.stopReason : 'done';
          this.states.set(agent, type === 'turn.interrupted' ? (p.mayHaveWritten ? 'uncertain' : 'retryable') : outcome);
        }
        if (this.speaker === agent) this.speaker = null;
        break;
      case 'rolecrew.turn.reconciled':
        if (agent) this.states.set(agent, { already_applied: 'done', retry: 'retryable', stop: 'stopped' }[p.decision]);
        break;
      case 'run.state_changed':
        this.runState = p.to;
        if (inactive.has(p.to)) {
          this.delegated.clear();
          this.speaker = null;
          for (const [id, state] of this.states) {
            if (busy(state)) this.states.set(id, p.to === 'paused' ? 'idle' : 'stopped');
          }
        }
        break;
    }
  }
}

function activity(history, pending, names, nodes, stopped) {
  const { ledger } = history;
  const requests = new Set(pending);
  const steps = ledger.plan.map(({ id, text, owner }) => {
    const status = ledger.statuses.get(id);
    const current = status === 'working' && !stopped;
    const request = current && pending.find(row => requests.has(row) && row.actor === owner);
    if (request) requests.delete(request);
    const items = owner && status === 'done' ? [names[owner] || owner] : [];
    return { id, title: text, state: status === 'done' ? 'done' : current ? 'current' : 'next', items,
      badge: request ? 'Waiting for you' : status === 'blocked' ? 'Blocked' : undefined, request };
  });
  for (const request of requests) steps.push({ id: request.key, title: request.text, state: 'current', badge: 'Waiting for you', request });
  if (!ledger.plan.length) {
    for (const node of nodes) {
      if (node.state === 'idle' || pending.some(row => row.actor === node.id)) continue;
      steps.push({ id: node.id, title: node.name, state: node.state === 'done' ? 'done' : 'current', items: [node.status] });
    }
  }
  return steps;
}

export function stageView(history, run) {
  const { stage, ledger, members } = history;
  const names = agentNames(run);
  const stopped = inactive.has(stage.runState ?? run.state);
  const pending = stopped ? [] : history.visible('Needs you').filter(row => row.approvalId);
  const handoffs = history.visible('Handoffs');
  const roster = new Map(members);
  for (const agent of run.agents ?? []) if (!roster.has(agent.agentId)) roster.set(agent.agentId, agent);
  for (const { fromAgent, toAgent } of stage.delegated.values()) {
    for (const id of [fromAgent, toAgent]) if (!roster.has(id)) roster.set(id, {});
  }
  for (const id of stage.states.keys()) if (id && !roster.has(id)) roster.set(id, {});
  const [lead] = roster.keys();
  const requesters = pending.map(row => row.request?.agentId ?? row.preview?.agentId ?? lead);
  const next = ledger.plan.find(item => (ledger.statuses.get(item.id) ?? 'pending') === 'pending')?.owner;
  const nodes = [...roster].map(([id, member]) => {
    const waiting = requesters.includes(id);
    // A summary can lag behind the approval decision. Only the open journal request can light the owner link.
    const raw = stage.states.get(id) ?? (member.state === 'awaiting_approval' ? 'idle' : member.state) ?? 'idle';
    const { icon, label } = agentState(waiting ? 'waiting' : stopped && busy(raw) ? 'stopped' : raw);
    const upNext = !stopped && icon === 'idle' && next === id;
    const status = upNext ? 'Next in plan' : label;
    return { id, name: names[id] || id, member, status, state: icon, upNext, uncertain: raw === 'uncertain' };
  });
  const waiting = requesters[0];
  const handoff = [...stage.delegated.values()].reverse().find(h => busy(stage.states.get(h.toAgent)));
  const speaker = stage.speaker && busy(stage.states.get(stage.speaker)) ? stage.speaker : null;
  const target = !stopped && (waiting ?? handoff?.toAgent ?? speaker);
  const links = nodes.map(({ id, state, upNext, uncertain }) => {
    if (id === target && waiting) return { from: id, to: null, tone: 'waiting', label: 'approval', flow: true };
    const from = id === lead ? null : lead;
    if (id === target && id !== lead) return { from: handoff?.fromAgent ?? lead, to: id, tone: 'accent',
      label: handoff ? 'handoff' : 'turn', flow: true };
    if (state === 'idle') return { from, to: id, tone: 'pending', label: upNext ? 'next' : 'idle' };
    const label = uncertain ? 'check' : state === 'waiting' ? 'wait' : stage.checked.has(id) ? 'checked' : agentState(state).label;
    return { from, to: id, tone: 'line', label };
  });
  const count = pending.length;
  const owner = { id: null, name: 'You', state: count ? 'waiting' : 'idle',
    status: count ? count + (count === 1 ? ' approval waiting' : ' approvals waiting') : 'Idle' };
  const flow = links.find(link => link.flow);
  const action = flow?.tone === 'accent' ? (names[flow.from] || flow.from) + ' → ' + (names[flow.to] || flow.to) + '. ' : '';
  const summary = action + [owner, ...nodes].map(n => n.name + ', ' + n.status + '.').join(' ');
  return { nodes, links, owner, summary, handoffs, steps: activity(history, pending, names, nodes, stopped),
    turns: stage.turns, reads: stage.reads, tests: stage.tests };
}

// Board coordinates. More than two workers extend the drawing vertically. Fit scales the drawing, never the toolbar.
export function stageLayout(count) {
  const workers = count - 1;
  const height = Math.max(300, workers * 112 + 16);
  const shift = (height - 300) / 2;
  const cards = [{ left: 16, top: 100 + shift, width: 144 }, { left: 232, top: 80 + shift, width: 186 }];
  for (let i = 0; i < workers; i++) {
    const top = workers === 1 ? 80 : workers === 2 ? 178 - 152 * i : 16 + 112 * (workers - i - 1);
    cards.push({ left: 508, top, width: 172 });
  }
  return { cards, height };
}
