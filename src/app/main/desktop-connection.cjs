'use strict';
const { EventEmitter } = require('node:events');
const { randomUUID } = require('node:crypto');

// Renderer subscriptions outlive a core process. Only subscriptions are replayable commands.
class DesktopConnection extends EventEmitter {
  constructor() {
    super();
    this.streams = new Map();
    this.receive = batch => {
      const stream = this.streams.get(batch.params.runId);
      if (!stream || !batch.params.events.length) return;
      stream.afterSeq = batch.params.events.at(-1).seq;
      this.emit('batch', batch);
    };
  }
  attach(client) {
    this.core?.off('batch', this.receive);
    this.core = client;
    if (!client) return;
    client.on('batch', this.receive);
    for (const stream of this.streams.values()) {
      if (!stream.confirmed) continue;
      stream.remote = this.subscribe(client, stream);
      stream.remote.catch(() => { if (this.core === client) client.close(); });
    }
  }
  subscribe(client, stream) {
    return client.request('events.subscribe', { runId: stream.runId, afterSeq: stream.afterSeq });
  }
  async resetSubscriptions() {
    await Promise.allSettled([...this.streams.values()].map(stream =>
      this.request('events.unsubscribe', { subscriptionId: stream.id })));
  }
  async request(method, params) {
    const client = this.core;
    if (method === 'events.unsubscribe') {
      const stream = [...this.streams.values()].find(item => item.id === params.subscriptionId);
      if (!stream) return {};
      this.streams.delete(stream.runId);
      if (client) {
        const remote = await stream.remote;
        if (client === this.core) await client.request(method, remote);
      }
      return {};
    }
    if (!client) throw new Error('Protocol client unavailable.');
    if (method !== 'events.subscribe') return client.request(method, params);
    if (this.streams.has(params.runId)) throw new Error('This run already has a subscription.');
    const stream = { id: randomUUID(), runId: params.runId, afterSeq: params.afterSeq };
    this.streams.set(stream.runId, stream);
    try {
      stream.remote = this.subscribe(client, stream);
      await stream.remote;
      stream.confirmed = true;
      return { subscriptionId: stream.id };
    } catch (error) {
      if (this.streams.get(stream.runId) === stream) this.streams.delete(stream.runId);
      throw error;
    }
  }
}
module.exports = { DesktopConnection };

