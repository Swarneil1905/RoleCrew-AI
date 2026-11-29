'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const { randomUUID } = require('node:crypto');
const { PipeClient } = require('../../src/app/main/pipe-client.cjs');
const net = require('node:net');
const path = require('node:path');
const { mkdtemp, rm } = require('node:fs/promises');
const { tmpdir } = require('node:os');
const root = path.resolve(__dirname, '../..');
async function launch(t, real = false) {
  const pipeName = 'rolecrew-test-' + randomUUID();
  const file = real ? 'src/core/RoleCrew.Host/bin/Release/net10.0/RoleCrew.Core.dll' : 'tests/RoleCrew.Tests.Transport/bin/Release/net10.0/RoleCrew.Tests.Transport.dll';
  const profilePath = await mkdtemp(path.join(tmpdir(), 'rolecrew-pipe-'));
  const child = spawn('dotnet', [path.join(root, file), ...(real ? [] : [pipeName, profilePath])], { stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true });
  t.after(async () => { const exited = once(child, 'exit'); if (child.exitCode === null && child.signalCode === null) { child.kill(); await exited; } await rm(profilePath, { recursive: true, force: true, maxRetries: 10, retryDelay: 100 }); });
  let errors = ''; child.stderr.on('data', b => errors += b);
  if (real) {
    child.stdin.write(JSON.stringify({ pipeName, launchToken: 'x'.repeat(64), profilePath }) + '\n');
  }
  await Promise.race([once(child.stdout, 'data'), once(child, 'exit').then(() => { throw new Error(errors || 'Core exited before READY'); })]);
  return { child, pipePath: '\\\\.\\pipe\\' + pipeName };
}
const options = { skip: process.platform !== 'win32', timeout: 20000 };
test('named pipe authenticates, requests, streams, resumes and cancels', options, async t => {
  const { pipePath } = await launch(t);
  await assert.rejects(PipeClient.connect(pipePath, 'wrong-token'), /Authentication/);
  const client = await PipeClient.connect(pipePath, 'fixture-token');
  t.after(() => client.close());
  assert.deepEqual(await client.request('system.ping', {}), {});
  await assert.rejects(client.request('shell.exec', { command: 'whoami' }), /not allowed/);
  await assert.rejects(client.request('runs.list', {}), /not implemented/);
  const abort = new AbortController();
  const blocked = client.request('inspector.spans', { runId: 'run' }, { signal: abort.signal });
  abort.abort();
  await assert.rejects(blocked, error => error.code === -32800);
  const seen = [];
  const first = new Promise(resolve => client.on('batch', batch => { seen.push(...batch.params.events); resolve(); }));
  await client.request('events.subscribe', { runId: 'run', afterSeq: 0 });
  await first;
  assert.equal(seen[0].seq, 1);
  client.close();
  await once(client, 'close');
  const resumed = await PipeClient.connect(pipePath, 'fixture-token');
  t.after(() => resumed.close());
  const rest = [];
  const complete = new Promise(resolve => resumed.on('batch', b => { rest.push(...b.params.events); if (rest.at(-1).seq === 3) resolve(); }));
  const sub = await resumed.request('events.subscribe', { runId: 'run', afterSeq: seen.at(-1).seq });
  await complete;
  await assert.rejects(resumed.request('events.subscribe', { runId: 'run', afterSeq: 3 }), /duplicate/);
  assert.deepEqual([...seen, ...rest].map(e => e.seq), [1, 2, 3]);
  await resumed.request('events.unsubscribe', sub);
  const again = await resumed.request('events.subscribe', { runId: 'run', afterSeq: 3 });
  await resumed.request('events.unsubscribe', again);
  assert.deepEqual(await resumed.request('system.ping', {}), {});
});
test('real Host bootstraps privately and exits when stdin closes', options, async t => {
  const { child, pipePath } = await launch(t, true);
  const client = await PipeClient.connect(pipePath, 'x'.repeat(64));
  t.after(() => client.close());
  assert.deepEqual(await client.request('system.ping', {}), {});
  await assert.rejects(client.request('events.subscribe', { runId: 'empty', afterSeq: 1 }), error => error.code === -32602);
  assert.deepEqual(await client.request('system.ping', {}), {});
  const exited = once(child, 'exit');
  child.stdin.end();
  assert.equal((await exited)[0], 0);
});
test('unauthenticated, mismatched version and invalid framed peers cannot dispatch', options, async t => {
  const { pipePath } = await launch(t);
  for (const request of [
    { jsonrpc: '2.0', id: '1', method: 'system.ping', params: {} },
    { jsonrpc: '2.0', id: '2', method: 'system.hello', params: { launchToken: 'fixture-token', clientVersion: '2.0.0' } },
  ]) {
    await new Promise(resolve => setTimeout(resolve, 50));
    const socket = net.createConnection(pipePath);
    await once(socket, 'connect');
    const client = new PipeClient(socket);
    await assert.rejects(client.request(request.method, request.params), /Authentication|incompatible/);
    client.close(); await once(client, 'close');
  }
  await new Promise(resolve => setTimeout(resolve, 50));
  const socket = net.createConnection(pipePath); await once(socket, 'connect');
  socket.on('error', () => {});
  const closed = once(socket, 'close'); socket.write('Content-Length: 99999999\r\n\r\n'); await closed;
  const client = await PipeClient.connect(pipePath, 'fixture-token');
  assert.deepEqual(await client.request('system.ping', {}), {}); client.close();
});

test('hello negotiates legacy summaries and creation events without changing journal history', options, async t => {
  const { pipePath } = await launch(t, true);
  const token = 'x'.repeat(64);
  const modern = await PipeClient.connect(pipePath, token);
  const run = await modern.request('runs.start', { crewId:'ollama:local', workspaceId:'repo', goal:'Check returns', crewFile:'analyst-debate' });
  assert.ok(run.agents.length > 1);
  async function creation(client) {
    const first = once(client, 'batch');
    const {subscriptionId} = await client.request('events.subscribe', {runId: run.runId, afterSeq: 0});
    const payload = (await first)[0].params.events[0].payload;
    await client.request('events.unsubscribe', {subscriptionId});
    return payload;
  }
  const recorded = await creation(modern);
  assert.ok(Object.hasOwn(recorded, 'budgetUsd') && Object.hasOwn(recorded.lead, 'writes'));
  modern.close(); await once(modern, 'close');

  const socket = net.createConnection(pipePath); await once(socket, 'connect');
  const legacy = new PipeClient(socket); t.after(() => legacy.close());
  const hello = await legacy.request('system.hello', {launchToken: token, clientVersion: '1.1.0'});
  assert.equal(hello.protocolVersion, '1.1.0');
  const keys = ['crewId','goal','lastSeq','runId','state'];
  assert.deepEqual(Object.keys(await legacy.request('runs.get', {runId:run.runId})).sort(), keys);
  assert.deepEqual(Object.keys((await legacy.request('runs.list', {})).runs[0]).sort(), keys);
  const {budgetUsd, ...expected} = recorded;
  delete expected.lead.writes;
  for (const member of expected.workers) delete member.writes;
  assert.deepEqual(await creation(legacy), expected);
});
