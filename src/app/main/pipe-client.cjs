'use strict';
const net = require('node:net');
const { EventEmitter } = require('node:events');
const { randomUUID } = require('node:crypto');
const { methods } = require('../protocol/generated/methods.cjs');
const allowlist = new Set(methods);
const MAX_BYTES = 1024 * 1024;

class PipeClient extends EventEmitter {
  static async connect(pipePath, launchToken, clientVersion = '1.2.0') {
    let socket;
    for (let attempt = 0; ; attempt++) {
      socket = net.createConnection(pipePath);
      try {
        await new Promise((resolve, reject) => { socket.once('connect', resolve); socket.once('error', reject); });
        break;
      } catch (error) {
        socket.destroy();
        if (attempt >= 40 || !['ENOENT', 'EBUSY'].includes(error.code)) throw error;
        await new Promise(resolve => setTimeout(resolve, 25));
      }
    }
    const client = new PipeClient(socket);
    try {
      const hello = await client.request('system.hello', { launchToken, clientVersion });
      if (!/^1\.\d+\.\d+(?:[-+][\w.-]+)?$/.test(hello.protocolVersion)) throw new Error('Incompatible core protocol.');
      client.protocolVersion = hello.protocolVersion;
      return client;
    } catch (error) { client.close(); throw error; }
  }
  constructor(socket) {
    super(); this.socket = socket; this.pending = new Map(); this.buffer = Buffer.alloc(0); this.cursors = new Map();
    socket.on('data', chunk => { try { this.receive(chunk); } catch (error) { this.fail(error); socket.destroy(); } });
    socket.on('error', error => this.fail(error));
    socket.on('close', () => { this.fail(new Error('Core connection closed.')); this.emit('close'); });
  }
  fail(error) { for (const p of this.pending.values()) { p.cleanup(); p.reject(error); } this.pending.clear(); }
  close() { this.socket.destroy(); }
  request(method, params, { signal } = {}) {
    if (!allowlist.has(method)) return Promise.reject(new Error('RPC method is not allowed.'));
    if (signal?.aborted) return Promise.reject(new Error('Request cancelled.'));
    if (this.socket.destroyed) return Promise.reject(new Error('Core connection closed.'));
    // A model download legitimately runs for hours; every other request must answer within 30 seconds.
    const limit = method === 'ollama.pull' ? 12 * 60 * 60 * 1000 : 30000;
    const id = randomUUID();
    const body = Buffer.from(JSON.stringify({ jsonrpc: '2.0', id, method, params }));
    if (body.length > MAX_BYTES) return Promise.reject(new Error('RPC frame too large.'));
    return new Promise((resolve, reject) => {
      const abort = () => { this.request('rpc.cancel', { requestId: id }).catch(() => {}); };
      const timeout = setTimeout(() => { this.pending.delete(id); cleanup(); reject(new Error('RPC request timed out.')); this.close(); }, limit);
      const cleanup = () => { clearTimeout(timeout); signal?.removeEventListener('abort', abort); };
      this.pending.set(id, { resolve, reject, cleanup, method, params });
      signal?.addEventListener('abort', abort, { once: true });
      this.socket.write(Buffer.concat([Buffer.from(`Content-Length: ${body.length}\r\n\r\n`), body]));
    });
  }
  receive(chunk) {
    this.buffer = Buffer.concat([this.buffer, chunk]);
    while (this.buffer.length) {
      const end = this.buffer.indexOf('\r\n\r\n');
      if (end < 0) { if (this.buffer.length > 128) throw new Error('Invalid frame header.'); return; }
      if (end > 124) throw new Error('Invalid frame header.');
      const match = /^Content-Length: ([0-9]+)$/.exec(this.buffer.subarray(0, end).toString('ascii'));
      const size = match ? Number(match[1]) : 0;
      if (!Number.isSafeInteger(size) || size < 1 || size > MAX_BYTES) throw new Error('Invalid frame length.');
      if (this.buffer.length < end + 4 + size) return;
      const value = JSON.parse(this.buffer.subarray(end + 4, end + 4 + size).toString('utf8'));
      this.buffer = this.buffer.subarray(end + 4 + size);
      if (value.jsonrpc !== '2.0') throw new Error('Invalid RPC version.');
      if (value.method === 'events.batch') {
        const { runId, events } = value.params ?? {};
        if (typeof runId !== 'string' || !Array.isArray(events) || !events.length || !this.cursors.has(runId)) throw new Error('Invalid event batch.');
        let previous = this.cursors.get(runId);
        for (const event of events) {
          if (event.runId !== runId || !Number.isSafeInteger(event.seq) || event.seq !== previous + 1) throw new Error('Event sequence gap.');
          previous = event.seq;
        }
        this.cursors.set(runId, previous);
        this.emit('batch', value);
      } else {
        const pending = this.pending.get(value.id);
        if (!pending) throw new Error('Unexpected response ID.');
        this.pending.delete(value.id); pending.cleanup();
        if (value.error) pending.reject(Object.assign(new Error(value.error.message), { code: value.error.code }));
        else if (!Object.hasOwn(value, 'result')) { pending.reject(new Error('Invalid RPC response.')); throw new Error('Invalid RPC response.'); }
        else {
          if (pending.method === 'events.subscribe') this.cursors.set(pending.params.runId, pending.params.afterSeq);
          pending.resolve(value.result);
        }
      }
    }
  }
}
module.exports = { PipeClient };
