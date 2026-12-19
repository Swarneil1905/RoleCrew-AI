import assert from 'node:assert/strict';
import { test } from 'node:test';
import { allChecks, healthItems, lastCheck, onCheck, recordCheck } from '../../src/app/renderer/connection-checks.mjs';
import { providerCatalog, providerStatus } from '../../src/app/renderer/models/models-model.mjs';

// QA-13: the status bar and Models read the same check, so they cannot disagree about Ollama.
const ollama = providerCatalog.find(provider => provider.id === 'ollama');
const connection = { connectionId: 'ollama', provider: 'ollama', endpoint: 'http://localhost:11434' };
const bar = () => healthItems([connection], allChecks())[0];
const models = () => providerStatus(ollama, connection, allChecks().ollama || null).label;

test('the status bar and Models read one check', () => {
  let heard = 0;
  const stop = onCheck(() => heard++);
  recordCheck('ollama', { reachable: true, modelCount: 4 }, '2026-12-19T10:00:00Z');
  assert.equal(bar().reachable, true);
  assert.equal(models(), 'Connected');
  assert.equal(lastCheck('ollama').checkedAt, '2026-12-19T10:00:00Z');
  recordCheck('ollama', { reachable: false, message: 'Ollama is not running.' }, '2026-12-19T10:05:00Z');
  assert.equal(bar().reachable, false);
  assert.equal(models(), 'Unreachable');
  assert.equal(heard, 2, 'every view hears each new check');
  stop();
  recordCheck('ollama', { reachable: true, modelCount: 4 });
  assert.equal(heard, 2, 'a view that stopped listening hears nothing');
});

test('a connection with no check yet is neither reachable nor broken', () => {
  recordCheck('ollama', null);
  assert.equal(lastCheck('ollama'), null);
  assert.equal(bar().checked, false);
  assert.equal(models(), 'Not tested');
});
