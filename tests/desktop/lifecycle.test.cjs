'use strict';
const assert = require('node:assert/strict');
const { test } = require('node:test');
const { once } = require('node:events');
const { spawn, execFileSync } = require('node:child_process');
const { mkdtemp, rm } = require('node:fs/promises');
const { tmpdir } = require('node:os');
const { createRequire } = require('node:module');
const path = require('node:path');

test('one Electron owner per profile, authenticated reattachment and saved history after core crash', {
  skip: process.platform !== 'win32', timeout: 75000
}, async t => {
  const root = path.resolve(__dirname, '../..');
  const electron = createRequire(path.join(root, 'src/app/package.json'))('electron');
  const profile = await mkdtemp(path.join(tmpdir(), 'rolecrew-lifecycle-'));
  t.after(() => rm(profile, { recursive: true, force: true, maxRetries: 12, retryDelay: 150 }));
  const fixture = operation => execFileSync('dotnet', [
    path.join(root, 'tests/RoleCrew.Tests.EventStore/bin/Release/net10.0/RoleCrew.Tests.EventStore.dll'), operation, profile
  ], { windowsHide: true, timeout: 15000 });
  fixture('seed-desktop');
  const args = [path.join(__dirname, 'lifecycle-main.cjs'), '--user-data-dir=' + profile];
  const launch = () => spawn(electron, args, { windowsHide: true, stdio: ['ignore', 'ignore', 'inherit', 'ipc'] });
  const first = launch();
  const exit = once(first, 'exit');
  t.after(async () => { if (first.exitCode === null && first.signalCode === null) { first.kill(); await exit; } });
  const queue = [];
  const inbox = new (require('node:events').EventEmitter)();
  first.on('message', message => { queue.push(message); inbox.emit('message'); });
  async function take(predicate) {
    const signal = AbortSignal.timeout(20000);
    for (;;) {
      const index = queue.findIndex(predicate);
      if (index !== -1) return queue.splice(index, 1)[0];
      await once(inbox, 'message', { signal });
    }
  }
  await take(value => value === 'online');
  async function inspect() {
    first.send('inspect');
    const result = await take(value => typeof value === 'object' || value === 'inspection failed');
    assert.equal(result.heading, 'RoleCrew AI');
    assert.equal(result.message, 'Saved before restart');
    return result.pid;
  }
  const original = await inspect();
  const second = launch();
  t.after(() => { if (second.exitCode === null && second.signalCode === null) second.kill(); });
  const secondExit = once(second, 'exit');
  await take(value => value === 'reused');
  assert.equal((await secondExit)[0], 0);
  assert.equal(await inspect(), original);
  first.send('follow');
  await take(value => value === 'following');
  fixture('fixture-lease');
  first.send('crash');
  await take(value => value === 'reconnecting');
  await take(value => value === 'online');
  first.send('await-recovery');
  assert.equal((await take(value => value?.recoveredAt)).recoveredAt, 7);
  const replacement = await inspect();
  assert.notEqual(replacement, original);
  fixture('verify-fence');
  first.send('quit');
  assert.equal((await exit)[0], 0);
  assert.throws(() => process.kill(replacement, 0), { code: 'ESRCH' });
});

