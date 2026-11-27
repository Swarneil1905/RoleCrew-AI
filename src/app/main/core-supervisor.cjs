'use strict';
const { EventEmitter, once } = require('node:events');
const { createInterface } = require('node:readline');
const { randomBytes, randomUUID } = require('node:crypto');
const { setTimeout: delay } = require('node:timers/promises');

function deadline(work, ms, signal) {
  const timeout = AbortSignal.timeout(ms);
  const combined = AbortSignal.any([signal, timeout]);
  combined.throwIfAborted();
  let abort;
  const interrupted = new Promise((_, reject) => {
    abort = () => reject(combined.reason);
    combined.addEventListener('abort', abort, { once: true });
  });
  return Promise.race([work, interrupted]).finally(() => combined.removeEventListener('abort', abort));
}

class CoreSupervisor extends EventEmitter {
  constructor({ profilePath, spawnCore, connect, publish, retryMs = 500, timeoutMs = 10000, pingMs = 5000 }) {
    super();
    Object.assign(this, { profilePath, spawnCore, connect, publish, retryMs, timeoutMs, pingMs });
    this.shutdown = new AbortController();
  }

  start() {
    this.running ??= this.run();
  }

  async stop() {
    this.shutdown.abort();
    await this.running;
  }

  async run() {
    const signal = this.shutdown.signal;
    let backoff = this.retryMs;
    while (!signal.aborted) {
      try {
        await this.serve(signal, () => { backoff = this.retryMs; });
      } catch {
        // Native errors can contain paths and request data. Publish only a lifecycle state.
      }
      this.publish(null);
      if (signal.aborted) break;
      this.emit('reconnecting');
      await delay(backoff, undefined, { signal }).catch(() => {});
      backoff = Math.min(15000, backoff * 2);
    }
  }

  async serve(stopping, healthy) {
    const child = this.spawnCore();
    const lifetime = new AbortController();
    const signal = AbortSignal.any([stopping, lifetime.signal]);
    const closed = new Promise(resolve => child.once('close', () => { lifetime.abort(); resolve(); }));
    child.on('error', () => lifetime.abort());
    child.stdin.on('error', () => lifetime.abort());
    const output = createInterface({ input: child.stdout });
    const bootstrap = {
      pipeName: 'rolecrew-' + randomUUID(),
      launchToken: randomBytes(32).toString('base64url'),
      profilePath: this.profilePath
    };
    let client;
    try {
      const ready = once(output, 'line', { signal });
      child.stdin.write(JSON.stringify(bootstrap) + '\n');
      if ((await deadline(ready, this.timeoutMs, signal))[0] !== 'READY') throw new Error('Core startup failed.');
      const connecting = this.connect(bootstrap);
      connecting.then(connected => { if (signal.aborted) connected.close(); }, () => {});
      client = await deadline(connecting, this.timeoutMs, signal);
      await deadline(client.request('system.ping', {}), this.timeoutMs, signal);
      this.publish(client);
      this.emit('online');
      while (!signal.aborted) {
        await delay(this.pingMs, undefined, { signal });
        await deadline(client.request('system.ping', {}), this.timeoutMs, signal);
        healthy();
      }
    } finally {
      this.publish(null);
      lifetime.abort();
      client?.close();
      output.close();
      child.stdin.end();
      const grace = AbortSignal.timeout(Math.min(this.timeoutMs, 3000));
      await Promise.race([closed, once(grace, 'abort')]);
      if (grace.aborted) child.kill();
      await closed;
    }
  }
}

module.exports = { CoreSupervisor };

