import { AgentOutput } from './agent-output.mjs';

export const filters = ['All', 'Needs you', 'Handoffs', 'Decisions', 'Tools'];
const filterKinds = { Handoffs: 'handoff', Decisions: 'decision', Tools: 'tools' };

export class ThreadHistory {
  output = new AgentOutput();
  rows = [];
  diffs = new Map();
  artifacts = new Map();
  branches = new Map();
  indexed = new Map();
  streaming = new Map();
  lastSeq = 0;
  dispatchDecision = null;
  lastApprovalSeq = 0;

  visible(filter) {
    if (filter === 'All') return this.rows;
    if (filter === 'Needs you') return this.rows.filter(row => row.pending);
    return this.rows.filter(row => row.kind === filterKinds[filter]);
  }

  row(event, kind, id = event.seq) {
    const key = kind + ':' + id;
    let row = this.indexed.get(key);
    if (!row) {
      row = { key, kind, at: event.at, actor: event.actor.id || event.actor.kind, text: '', state: '' };
      this.indexed.set(key, row);
      this.rows.push(row);
    }
    return row;
  }

  append(events) {
    for (const event of events) {
      if (event.seq <= this.lastSeq) continue;
      this.lastSeq = event.seq;
      const p = event.payload;
      switch (event.type) {
        case 'message.started':
        case 'message.delta':
        case 'message.completed': {
          const row = this.row(event, 'message', p.messageId);
          row.text += p.text || '';
          if (event.type === 'message.completed') {
            row.state = '';
            this.streaming.delete(row.key);
          } else {
            row.state = 'Streaming';
            this.streaming.set(row.key, p.turnId);
          }
          break;
        }
        case 'turn.interrupted':
        case 'run.state_changed': {
          if (event.type === 'run.state_changed') {
            if (this.dispatchDecision?.pending && p.from === 'awaiting_approval') {
              this.dispatchDecision.pending = false;
              this.dispatchDecision.state = p.to === 'running' ? 'Approved' : p.to.replaceAll('_', ' ');
              this.dispatchDecision.note = p.reason;
            }
            Object.assign(this.row(event, 'state'), { text: p.reason, state: p.to.replaceAll('_', ' ') });
            if (['paused','cancelled','failed','completed','needs_reconciliation'].includes(p.to)) {
              for (const row of this.visible('Needs you')) {
                row.pending = false;
                row.state = 'Closed';
                row.note = p.reason;
              }
            }
            if (!['paused','cancelled','failed','needs_reconciliation'].includes(p.to)) break;
          }
          this.output.interrupt(p.turnId);
          for (const [key, turnId] of this.streaming) {
            if (p.turnId && turnId !== p.turnId) continue;
            this.indexed.get(key).state = 'Partial';
            this.streaming.delete(key);
          }
          break;
        }
        case 'rolecrew.workspace.lease_granted':
          this.branches.set(p.agentId, p.branch);
          break;
        case 'rolecrew.workspace.lease_released':
          this.branches.delete(p.agentId);
          break;
        case 'rolecrew.workspace.diff_updated': {
          const id = p.proposalId ?? 'event:' + event.seq;
          const actor = event.actor.id || event.actor.kind;
          const diff = this.diffs.get(id) ?? { id, actor, at: event.at, branch: this.branches.get(actor), files: new Map() };
          for (const file of p.files) diff.files.set(file.path, file);
          diff.state = p.state ?? 'recorded';
          this.diffs.set(id, diff);
          break;
        }
        case 'message.user_posted':
          Object.assign(this.row(event, 'user'), { text: p.text, actor: event.actor.kind === 'user' ? 'You' : event.actor.id || event.actor.kind });
          break;
        case 'rolecrew.artifact.recorded':
          this.artifacts.set(p.artifactId, p);
          break;
        case 'tool.started':
        case 'tool.completed': {
          const row = this.row(event, 'tools', p.turnId);
          row.calls ??= new Map();
          if (event.actor.kind === 'agent') {
            const agent = event.actor.id || row.actor;
            if (event.type === 'tool.started') this.output.begin(agent, p.turnId, p.toolCallId, p.name);
            else {
              this.output.finish(agent, p.turnId, p.toolCallId);
              if (typeof p.text === 'string') this.output.record(agent, p.text);
            }
          }
          const { text: capturedOutput, ...metadata } = p;
          row.calls.set(p.toolCallId, { ...row.calls.get(p.toolCallId), ...metadata });
          break;
        }
        case 'rolecrew.handoff.started':
        case 'rolecrew.handoff.completed': {
          const row = this.row(event, 'handoff', p.handoffId);
          if (p.fromAgent) Object.assign(row, { actor: p.fromAgent + ' → ' + p.toAgent, text: p.task, inputs: p.inputs });
          if (p.status) Object.assign(row, { state: p.status, artifact: p.artifactId });
          break;
        }
        case 'rolecrew.approval.requested':
        case 'rolecrew.approval.decided': {
          const row = this.row(event, 'decision', p.approvalId);
          if (event.type.endsWith('requested')) this.lastApprovalSeq = event.seq;
          if (event.type.endsWith('requested')) Object.assign(row, {
            approvalId: p.approvalId, actor: p.agentId || row.actor, request: p,
            preview: this.indexed.get('decision:' + p.previewId)?.preview ?? row.preview,
            text: p.detail, state: 'Needs you', pending: true, rule: p.rule
          });
          else Object.assign(row, { state: p.decision, pending: false, note: p.note });
          break;
        }
        case 'rolecrew.ledger.updated':
          if (p.section === 'decisions') Object.assign(this.row(event, 'decision'), { text: p.value, state: p.op });
          break;
        case 'rolecrew.dispatch.previewed':
          this.lastApprovalSeq = event.seq;
          this.dispatchDecision = Object.assign(this.row(event, 'decision', p.previewId), {
            approvalId: p.previewId, actor: p.agentId || event.actor.id || event.actor.kind, preview: p, rule: p.rule,
            text: 'Dispatch to ' + p.provider + ' / ' + p.model, state: 'Needs you', pending: true
          });
          break;
      }
    }
  }
}
