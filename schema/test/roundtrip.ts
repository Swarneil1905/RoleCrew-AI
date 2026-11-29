import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { test } from 'node:test';
import type { EventsBatch, UsageRecordedEvent } from '../../src/app/protocol/generated/protocol.ts';
import { parseBatch, parseRequest, parseResponse, requireCompatible } from '../wire.ts';

const project = fileURLToPath(new URL('../../tests/ProtocolRoundTrip/', import.meta.url));
const driver = path.join(project, 'bin/Release/net10.0/ProtocolRoundTrip.dll');
function dotnet(command: string, input?: string): string {
  return execFileSync('dotnet', [driver, command], { input, encoding: 'utf8' });
}

test('C# → TypeScript → C# preserves tags, Unicode, decimals, order and nullable fields', () => {
  const batch = parseBatch(JSON.parse(dotnet('emit')));
  const first = batch.params.events[0];
  assert.ok(first && first.type === 'message.delta');
  assert.equal(first.payload.text, 'Profit €42\n第二行');
  const usage: UsageRecordedEvent = {
    ...first, type: 'rolecrew.usage.recorded', seq: 2, eventId: '01ARZ3NDEKTSV4RRFFQ69G5FAZ',
    correlationId: null, payload: { turnId: first.payload.turnId, tokensIn: 12, tokensOut: 17,
      priceStatus: 'known', usd: '0.125' }
  };
  const reply: EventsBatch = { ...batch, params: { ...batch.params, events: [first, usage] } };
  const returned = parseBatch(JSON.parse(dotnet('read', JSON.stringify(reply))));
  assert.equal(returned.params.events[1]?.seq, 2);
  assert.deepEqual(returned.params.events.map(e => e.payload), reply.params.events.map(e => e.payload));
});

test('both peers reject different major versions and malformed SemVer', () => {
  dotnet('versions');
  for (const version of ['1.0.0', '1.23.4', '1.1.0-rc.1+local']) requireCompatible(version);
  for (const version of ['2.0.0', '0.9.0', '01.0.0', '1', '1.2.3-01', '1.0.0\n'])
    assert.throws(() => requireCompatible(version));
});

test('both validators agree on the handshake, RPC correlation and the event catalog', () => {
  const hello = { jsonrpc: '2.0', id: 'req-1', method: 'system.hello', params: { launchToken: 'fixture', clientVersion: '1.4.0' } };
  const response = (result: unknown) => ({ jsonrpc: '2.0', id: hello.id, result });
  const helloResult = { protocolVersion: '1.2.0', capabilities: [] };
  const source = parseBatch(JSON.parse(dotnet('emit')));
  const base = source.params.events[0]!;
  const event = (type: string, payload: unknown, seq = 1) => ({ ...base, type, payload, seq });
  const batch = (...events: unknown[]) => ({ ...source, params: { ...source.params, events } });
  type Case = { name: string; kind: 'request' | 'response' | 'batch'; value: unknown; ok: boolean; request?: typeof hello };
  const cases: Case[] = [];
  const check = (name: string, kind: Case['kind'], value: unknown, ok: boolean) =>
    cases.push({ name, kind, value, ok, ...(kind === 'response' ? { request: hello } : {}) });
  check('pending across all runs', 'request', { ...hello, method: 'approvals.list', params: {} }, true);
  check('pending for one run', 'request', { ...hello, method: 'approvals.list', params: { runId: 'one' } }, true);
  check('empty run filter', 'request', { ...hello, method: 'approvals.list', params: { runId: '' } }, false);
  check('compatible request', 'request', hello, true);
  check('invalid params', 'request', { ...hello, params: {} }, false);
  check('unsupported major in request', 'request', { ...hello, params: { ...hello.params, clientVersion: '2.0.0' } }, false);
  check('unknown method', 'request', { ...hello, method: 'unknown.method' }, false);
  check('compatible response', 'response', response(helloResult), true);
  check('unsupported major in response', 'response', response({ ...helloResult, protocolVersion: '2.0.0' }), false);
  check('wrong method result', 'response', response({ runs: [] }), false);
  check('wrong response id', 'response', { ...response(helloResult), id: 'other' }, false);
  check('typed error', 'response', { jsonrpc: '2.0', id: hello.id, error: { code: -32602, message: 'Invalid parameters' } }, true);
  check('both error and result', 'response', { ...response(helloResult), error: { code: -1, message: 'Failed' } }, false);

  const samples = [
    event('run.created', { crewId: 'sales', crewSnapshotHash: 'snapshot', goal: 'Review sales', workspace: 'sales' }),
    event('turn.started', { turnId: 'turn', agentId: 'analyst', leaseExpiresAt: base.at, previewId: 'preview' }),
    base,
    event('rolecrew.handoff.started', { handoffId: 'h', fromAgent: 'lead', toAgent: 'analyst', task: 'Review', inputs: [] }),
    event('rolecrew.approval.decided', { approvalId: 'a', decision: 'approve' }),
    event('rolecrew.ledger.updated', { section: 'facts', op: 'append', value: 'Validated the total.' }),
    event('rolecrew.usage.recorded', { turnId: 'turn', tokensIn: 1, tokensOut: 3, usd: '123456789012345678.000000001', priceStatus: 'known' })
  ];
  check('all seven event families', 'batch', batch(...samples.map((e, i) => ({ ...e, seq: i + 1 }))), true);
  check('unknown price', 'batch', batch(event('rolecrew.usage.recorded', { turnId: 'turn', tokensIn: 1, tokensOut: 0, usd: null, priceStatus: 'unknown' })), true);
  const speaker = { agentId: 'analyst', strategy: 'rule-based', reason: 'The lead mentioned @analyst.' };
  const huddle = { crewId: 'crew', crewSnapshotHash: 'hash', goal: 'Review', workspace: 'local', speakerSelection: 'round-robin' };
  check('huddle round limit', 'batch', batch(event('run.created', { ...huddle, maxRounds: 2, completionAgent: 'editor' })), true);
  check('invalid huddle round limit', 'batch', batch(event('run.created', { ...huddle, maxRounds: 0 })), false);
  check('huddle speaker', 'batch', batch(event('rolecrew.huddle.speaker_selected', speaker)), true);
  check('unknown huddle strategy', 'batch', batch(event('rolecrew.huddle.speaker_selected', { ...speaker, strategy: 'unknown' })), false);
  check('huddle requires a reason', 'batch', batch(event('rolecrew.huddle.speaker_selected', { ...speaker, reason: '' })), false);
  check('durable write intent', 'batch', batch(event('rolecrew.turn.write_intent', { turnId: 'turn', leaseId: 'attempt' })), true);
  check('owner resolved write', 'batch', batch(event('rolecrew.turn.reconciled', {
    turnId: 'turn', leaseId: 'attempt', decision: 'already_applied' })), true);
  check('unknown resolution', 'batch', batch(event('rolecrew.turn.reconciled', {
    turnId: 'turn', leaseId: 'attempt', decision: 'guess' })), false);
  check('unknown price cannot claim a zero cost', 'batch', batch(event('rolecrew.usage.recorded', { turnId: 'turn', tokensIn: 1, tokensOut: 0, usd: '0', priceStatus: 'unknown' })), false);
  check('known price must carry a decimal amount', 'batch', batch(event('rolecrew.usage.recorded', { turnId: 'turn', tokensIn: 1, tokensOut: 0, usd: null, priceStatus: 'known' })), false);
  check('wrong payload for discriminator', 'batch', batch(event('message.delta', { approvalId: 'a' })), false);
  check('unsupported event revision', 'batch', batch({ ...base, version: 2 }), false);
  check('unsupported event type', 'batch', batch({ ...base, type: 'unknown.event' }), false);
  check('different run', 'batch', batch({ ...base, runId: 'other' }), false);
  check('sequence gap', 'batch', batch(base, { ...base, seq: 3 }), false);
  check('invalid timestamp', 'batch', batch({ ...base, at: 'yesterday' }), false);
  for (const at of ['2026-11-27t00:00:00z', '2026-11-27 00:00:00Z', '2016-12-31T23:59:60Z',
    '0000-01-01T00:00:00Z', '2026-02-29T00:00:00Z', '2026-11-27T00:00:00.12345678Z'])
    check('unsupported timestamp ' + at, 'batch', batch({ ...base, at }), false);
  for (const at of ['2024-02-29T00:00:00Z', '2026-11-27T12:34:56.1234567+00:00'])
    check('supported UTC timestamp ' + at, 'batch', batch({ ...base, at }), true);
  check('unsafe JS sequence', 'batch', batch({ ...base, seq: 2 ** 53 }), false);
  check('unknown field', 'batch', batch({ ...base, extra: true }), false);

  const core = JSON.parse(dotnet('cases', JSON.stringify(cases))) as boolean[];
  for (const [i, c] of cases.entries()) {
    const read = () => {
      if (c.kind === 'batch') return parseBatch(c.value);
      if (c.kind === 'request') return parseRequest(c.value);
      return parseResponse(parseRequest(hello), c.value);
    };
    if (c.ok) assert.doesNotThrow(read, 'TypeScript: ' + c.name);
    else assert.throws(read, 'TypeScript: ' + c.name);
    assert.equal(core[i], c.ok, 'C#: ' + c.name);
  }
});

test('strict peers negotiate the complete v1.1 or v1.2 run summary for get and list', () => {
  const base = {runId: 'sample', crewId: 'crew', goal: 'Compare returns', state: 'planned', lastSeq: 1};
  const full = { ...base, createdAt: '2026-11-28T00:00:00Z', updatedAt: '2026-11-28T00:00:00Z',
    crewName: 'crew', budgetUsd: null, spentUsd: null, stepLabel: '', pendingApprovals: 0, worktreeBranch: null, agents: [] };
  const cases = [];
  for (const method of ['runs.get', 'runs.list'] as const) {
    const request = {jsonrpc: '2.0', id: 'r', method, params: method === 'runs.get' ? {runId:'sample'} : {}};
    for (const [peerVersion, summary, ok] of [
      ['1.1.0', base, true], ['1.2.0', base, false], ['1.1.0', full, false], ['1.2.0', full, true]
    ] as const) {
      const value = {jsonrpc: '2.0', id: 'r', result: method === 'runs.list' ? {runs:[summary]} : summary};
      cases.push({kind:'response', request, value, peerVersion, ok});
      const read = () => parseResponse(request, value, peerVersion);
      if (ok) assert.doesNotThrow(read); else assert.throws(read);
    }
  }
  assert.deepEqual(JSON.parse(dotnet('cases', JSON.stringify(cases))), cases.map(c => c.ok));
});
