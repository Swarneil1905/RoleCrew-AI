import test from 'node:test';
import assert from 'node:assert/strict';
import { agentHeader, agentUsage, modelProvider } from '../../src/app/renderer/agents-model.mjs';
import { ThreadHistory } from '../../src/app/renderer/thread-model.mjs';

test('agent headers name a provider and crews say where and how each agent runs', () => {
  assert.deepEqual(agentHeader('---\nname: a\ndescription: d\nmodel: qwen3:14b\n---\nBody'), { name: 'a', description: 'd', model: 'qwen3:14b' });
  assert.deepEqual(agentHeader('---\nname: [\n---\nBroken'), {}, 'a malformed header reads as empty');
  assert.deepEqual(['qwen3:14b', 'ollama:llama3', 'claude-sonnet-4', 'gpt-5', 'gemini-2.5-pro', 'inherit', undefined, 'custom'].map(modelProvider),
    ['ollama', 'ollama', 'anthropic', 'openai', 'gemini', null, null, null]);
  const usage = agentUsage([{ crewId: 'c', yaml: 'name: c\nmain: {agent: lead, access: write}\nsubagents: [{agent: helper, runtime: codex}, {agent: lead}]' },
    { crewId: 'broken', yaml: 'main: [' }]);
  assert.deepEqual(usage.get('lead'), [{ crewId: 'c', role: 'main', runtime: 'ollama', kind: 'model', writes: true },
    { crewId: 'c', role: 'subagent', runtime: 'ollama', kind: 'model', writes: false }]);
  assert.deepEqual(usage.get('helper'), [{ crewId: 'c', role: 'subagent', runtime: 'codex', kind: 'cli', writes: false }]);
});

test('an inbox entry becomes the same approval row the thread builds from the journal', async () => {
  const { inboxRow } = await import('../../src/app/renderer/review-model.mjs');
  const payload = { approvalId: 'w', kind: 'write', agentId: 'lead', turnId: 't', proposalId: 't/p', previewId: 'p', detail: 'Write a',
    files: ['a'], estUsd: null, rule: 'r' };
  const history = new ThreadHistory();
  history.append([{ seq: 7, at: 'x', type: 'rolecrew.approval.requested', actor: { kind: 'system' }, payload }]);
  const thread = history.visible('Needs you')[0];
  const inbox = inboxRow({ ...payload, runId: 'r', seq: 7, requestedAt: 'x' }, undefined);
  assert.deepEqual([inbox.approvalId, inbox.text, inbox.actor, inbox.request.proposalId, inbox.requestSeq],
    [thread.approvalId, thread.text, thread.actor, thread.request.proposalId, thread.requestSeq]);
});
