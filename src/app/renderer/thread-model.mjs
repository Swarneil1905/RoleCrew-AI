import { LedgerModel, ledgerAuthor } from './ledger-model.mjs';
import { AgentOutput } from './agent-output.mjs';
import { RunStage } from './run-stage-model.mjs';

export const filters = ['All', 'Needs you', 'Handoffs', 'Decisions', 'Tools'];
const filterKinds = { Handoffs: 'handoff', Decisions: 'decision', Tools: 'tools' };

export class ThreadHistory {
  stage = new RunStage();
  successfulTurns = new Set();
  output = new AgentOutput();
  ledger = new LedgerModel();
  rows = [];
  events = []; // Compact journal index for the Events panel: { seq, at, type, actor }.
  diffs = new Map();
  artifacts = new Map();
  branches = new Map();
  indexed = new Map();
  streaming = new Map();
  openHandoffs = new Set();
  handoffEvents = null;
  lastSeq = 0;
  dispatchDecision = null;
  heldQuestions = new Set();
  lastApprovalSeq = 0;
  working = null; // { agent, since } from turn.started until the model's first text, a tool call or the turn's end (QA-02).
  members = new Map(); // agentId → { model, instructions, writes }, from run.created.

  visible(filter) {
    if (filter === 'All') return this.rows;
    if (filter === 'Needs you') return this.rows.filter(row => row.pending);
    return this.rows.filter(row => row.kind === filterKinds[filter]);
  }

  row(event, kind, id = event.seq) {
    const key = kind + ':' + id;
    let row = this.indexed.get(key);
    if (!row) {
      row = { key, kind, seq:event.seq, actorKind:event.actor.kind, at: event.at, actor: event.actor.id || event.actor.kind, text: '', state: '' };
      this.indexed.set(key, row);
      this.rows.push(row);
    }
    return row;
  }

  append(events) {
    for (const event of events) {
      if (event.seq <= this.lastSeq) continue;
      this.lastSeq = event.seq;
      this.stage.append(event);
      this.events.push({ seq: event.seq, at: event.at, type: event.type, actor: event.actor.id || event.actor.kind });
      const p = event.payload;
      // Overlapping handoffs share the same committed envelopes. Outside a handoff
      // the thread keeps only its ordinary row projections.
      if (event.type === 'rolecrew.handoff.started') {
        this.handoffEvents ??= [];
        this.openHandoffs.add(p.handoffId);
        this.row(event, 'handoff', p.handoffId).trace = {
          events: this.handoffEvents, start: this.handoffEvents.length, runId: event.runId, handoffId: p.handoffId
        };
      }
      if (this.handoffEvents) {
        this.handoffEvents.push(event);
        if (event.type === 'rolecrew.handoff.completed' && this.openHandoffs.delete(p.handoffId)) {
          this.row(event, 'handoff', p.handoffId).trace.end = this.handoffEvents.length;
        }
        if (event.type === 'run.state_changed' && ['completed', 'cancelled', 'failed', 'paused', 'needs_reconciliation'].includes(p.to)) {
          for (const id of this.openHandoffs) delete this.indexed.get('handoff:' + id).trace;
          this.openHandoffs.clear();
        }
        if (!this.openHandoffs.size) this.handoffEvents = null;
      }
      if (event.type === 'turn.started') this.working = { agent: event.actor.id || 'Agent', since: event.at };
      else if (['message.started', 'tool.started', 'turn.completed', 'turn.interrupted', 'run.state_changed'].includes(event.type)) this.working = null;
      switch (event.type) {
        case 'rolecrew.model.finished':
          if (p.replyIssue) {
            Object.assign(this.row(event, 'state'), { text: p.replyIssue, state: '', replyIssue: true });
          }
          break;
        case 'turn.completed':
          if (p.stopReason === 'completed') this.successfulTurns.add(p.turnId);
          break;
        case 'message.started':
        case 'message.delta':
        case 'message.completed': {
          const row = this.row(event, 'message', p.messageId);
          row.turnId = p.turnId;
          row.text += p.text || '';
          if (event.type === 'message.completed') {
            row.complete = true;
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
              this.dispatchDecision.state = p.to === 'running' ? 'Approved' : stateWords[p.to] || 'Closed';
              this.dispatchDecision.note = p.reason;
            }
            // QA-06: an owner-facing sentence and no raw state word. The approval card already says Needs you.
            const sentence = stateSentence(p, event.actor);
            if (sentence) Object.assign(this.row(event, 'state'), { text: sentence, state: '' });
            // Recovery defers turnless questions until the core asks again, without a second request event.
            if (p.to === 'awaiting_approval') {
              for (const row of this.heldQuestions) Object.assign(row, { pending: true, state: 'Needs you', note: null });
              this.heldQuestions.clear();
            }
            if (['paused','cancelled','failed','completed','needs_reconciliation'].includes(p.to)) {
              this.heldQuestions.clear();
              for (const row of this.visible('Needs you')) {
                if (p.to === 'needs_reconciliation' && row.request?.kind === 'ask_human' && !row.request.turnId) this.heldQuestions.add(row);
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
        case 'run.created':
          this.huddleStrategy = p.speakerSelection;
          for (const member of [p.lead, ...(Array.isArray(p.workers) ? p.workers : [])])
            if (member?.agentId) this.members.set(member.agentId, { model: member.model, instructions: member.instructions, writes: member.writes });
          break;
        case 'rolecrew.huddle.speaker_selected':
          Object.assign(this.row(event, 'decision'), { text: p.agentId + ' speaks next', note: p.reason });
          break;
        case 'rolecrew.workspace.lease_granted':
          this.branches.set(p.agentId, p.branch);
          break;
        case 'rolecrew.workspace.lease_released':
          this.branches.delete(p.agentId);
          break;
        case 'rolecrew.workspace.diff_updated': {
          const id = p.proposalId ?? 'event:' + event.seq;
          const actor = event.actor.id || event.actor.kind;
          const diff = this.diffs.get(id) ?? { id, actor, at: event.at, branch: this.branches.get(actor), files: new Map(), history: new Map() };
          diff.state = p.state ?? 'recorded';
          for (const file of p.files) {
            diff.files.set(file.path, { ...file, state: diff.state, seq: event.seq });
            // A runtime may update one proposal in place (proposed, then applied); keep what each event recorded.
            diff.history.set(file.path, [...(diff.history.get(file.path) ?? []), { ...file, state: diff.state, seq: event.seq }]);
          }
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
          // A failed tool's text is its reason ("git ls-tree did not finish ..."); successful output stays in the Output panel.
          const failure = p.ok === false && typeof capturedOutput === 'string' ? { failure: capturedOutput.slice(0, 300) } : {};
          row.calls.set(p.toolCallId, { ...row.calls.get(p.toolCallId), ...metadata, ...failure });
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
          this.heldQuestions.delete(row);
          if (event.type.endsWith('requested')) this.lastApprovalSeq = event.seq;
          if (event.type.endsWith('requested')) Object.assign(row, {
            approvalId: p.approvalId, actor: p.agentId || row.actor, request: p, requestSeq: event.seq,
            preview: this.indexed.get('decision:' + p.previewId)?.preview ?? row.preview,
            text: p.detail, state: 'Needs you', pending: true, rule: p.rule
          });
          else Object.assign(row, { state: p.decision, pending: false, note: p.note });
          break;
        }
        case 'rolecrew.usage.recorded':
          this.ledger.receipt(event.actor.id || event.actor.kind, p);
          break;
        case 'rolecrew.ledger.updated':
          this.ledger.update(p, { actor: ledgerAuthor(event.actor), at: event.at });
          if (p.section === 'decisions') Object.assign(this.row(event, 'decision'),
            { text: p.value, state: p.op, actor: ledgerAuthor(event.actor) || 'Author unknown' });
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

export function handoffTraceEvents(record, trace) {
  if (!record || !Number.isInteger(record.end) || record.runId !== trace.runId || record.handoffId !== trace.handoffId ||
      !Number.isSafeInteger(trace.fromSeq) || !Number.isSafeInteger(trace.toSeq) || trace.fromSeq > trace.toSeq) return [];
  return record.events.slice(record.start, record.end).filter(event => event.seq >= trace.fromSeq && event.seq <= trace.toSeq);
}

// "Lead is working · 2m 10s": the line under the thread while a model has started but sent nothing yet.
export function workingText(working, now = Date.now()) {
  const seconds = Math.max(0, Math.floor((now - Date.parse(working.since)) / 1000));
  const minutes = Math.floor(seconds / 60);
  return `${working.agent} is working · ${minutes ? `${minutes}m ${seconds % 60}s` : `${seconds}s`}`;
}

// The words the owner reads for run states, in every view (QA-06).
export const stateWords = { cancelled: 'Stopped', paused: 'Paused', failed: 'Failed', completed: 'Done', needs_reconciliation: 'Needs you' };

// Stored reasons from older runs and from the engine, rewritten as plain sentences. Null hides a row that repeats the approval card.
const sentences = new Map([
  ['Review the dispatch preview before sending.', null],
  ['Owner requested a fresh dispatch preview', 'You asked for a fresh preview.'],
  ['Owner approved the exact dispatch preview.', 'You approved.'],
  ['Owner answered the crew.', 'You answered the crew.'],
  ['Owner paused the run', 'You paused the run.'],
  ['owner resumed', 'You resumed the run.'],
  ['owner reconciled interrupted writes', 'You reviewed the interrupted changes, and the run continued.'],
  ['Assistant completed its reply.', 'The agent finished its reply.']]);
export function stateSentence(p, actor) {
  if (p.reason === 'Dispatch approved.') return actor?.kind === 'user' ? 'You approved.' : 'Approved automatically under this crew\'s rules.';
  return sentences.has(p.reason) ? sentences.get(p.reason) : p.reason || null;
}
