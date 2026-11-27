const assert = require('node:assert/strict');
const { test } = require('node:test');
const { once, EventEmitter } = require('node:events');
const { PassThrough } = require('node:stream');
const path = require('node:path');
const { spawn } = require('node:child_process');
const { setTimeout: delay } = require('node:timers/promises');
const { CoreSupervisor } = require('../../src/app/main/core-supervisor.cjs');

test('a core exit closes its Windows job and reaps its fixture descendant', { skip: process.platform !== 'win32' }, async t => {
  const { containCore } = require('../../src/app/main/windows-job.cjs');
  const child = spawn(process.execPath, [path.join(__dirname, 'job-child.cjs')], { stdio: ['pipe', 'pipe', 'ignore'], windowsHide: true });
  t.after(() => child.kill());
  containCore(child);
  const pidLine = once(child.stdout, 'data', { signal: AbortSignal.timeout(5000) });
  child.stdin.write('go');
  const pid = Number((await pidLine)[0].toString().trim());
  assert.ok(Number.isInteger(pid) && pid > 0);
  process.kill(pid, 0);
  child.kill();
  const deadline = Date.now() + 5000;
  while (Date.now() < deadline) {
    try { process.kill(pid, 0); } catch (error) { if (error.code === 'ESRCH') return; throw error; }
    await delay(50);
  }
  throw new Error('Core fixture descendant survived its job.');
});

test('a core is published only after hello and ping; crash replaces it, shutdown cannot restart it', async () => {
  const children = [], clients = [], boot = [];
  const spawnCore = () => {
    const child = new EventEmitter();
    child.stdin = new PassThrough();
    child.stdout = new PassThrough();
    child.stdin.once('data', data => { boot.push(JSON.parse(data)); child.stdout.write('READY\n'); });
    child.kill = () => child.emit('close', 1);
    child.stdin.on('finish', () => child.emit('close', 0));
    children.push(child);
    return child;
  };
  const supervisor = new CoreSupervisor({
    profilePath: 'disposable', spawnCore, retryMs: 5, timeoutMs: 1000,
    connect: async () => ({ request: async method => assert.equal(method, 'system.ping'), close() {} }),
    publish: client => clients.push(client)
  });
  const ready = once(supervisor, 'online');
  supervisor.start();
  supervisor.start();
  await ready;
  assert.equal(children.length, 1);
  const recovered = once(supervisor, 'online');
  children[0].kill();
  await recovered;
  assert.equal(children.length, 2);
  assert.notEqual(boot[0].launchToken, boot[1].launchToken);
  assert.notEqual(boot[0].pipeName, boot[1].pipeName);
  assert.equal(boot[1].profilePath, boot[0].profilePath);
  assert.ok(clients.includes(null));
  await supervisor.stop();
  assert.equal(children.length, 2);
  assert.equal(clients.at(-1), null);
});

