import test from 'node:test';
import assert from 'node:assert/strict';
import { AgentOutput, findLines } from '../../src/app/renderer/agent-output.mjs';

test('output is isolated by agent, bounded, searchable and inert', () => {
  const log = new AgentOutput(2);
  log.record('reviewer', 'review');
  log.record('builder', 'old');
  log.record('builder', '\x1b[31mBuild\x1b[0m\r\nsecond');
  log.record('builder', 'BUILD done');
  assert.equal(log.read('builder'), 'Build\nsecond\nBUILD done');
  assert.deepEqual(findLines(log.read('builder'), 'build'), ['Build','BUILD done']);
  assert.equal(log.read('reviewer'), 'review');
  assert.equal(log.read('unknown'), '');
  assert.ok(log.trimmed.has('builder'));
});
