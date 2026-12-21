import test from 'node:test';
import assert from 'node:assert/strict';
import { installedStats } from '../../src/app/renderer/models/models-model.mjs';

test('chat and tools count installed chat models even when off, sizes include embeddings', () => {
  const models = [{ supportsTools: true, enabled: false }, { embeddingsOnly: true, supportsTools: true }, { supportsVision: true }];
  assert.deepEqual(installedStats(models, [{ sizeBytes: 1200000000 }, { sizeBytes: 300000000 }, { sizeBytes: 500000000 }]),
    { chat: 2, tools: 1, disk: '2.0 GB' });
});

test('unknown model sizes do not appear as zero or a partial total', () => {
  assert.equal(installedStats([], [{ sizeBytes: 100 }, { sizeBytes: 0 }]).disk, 'Unknown');
  assert.equal(installedStats([], []).disk, '0 B');
  assert.equal(installedStats([], null).disk, 'Unknown');
});
