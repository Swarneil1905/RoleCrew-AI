import { test } from 'node:test';
import assert from 'node:assert/strict';
import { recipientModel } from '../../src/app/renderer/composer-model.mjs';

test('only the chosen member supplies a composer model', () => {
  const agents = [{ agentId: 'lead', model: 'a' }, { agentId: 'writer', model: 'b' }, { agentId: 'cli' }];
  assert.equal(recipientModel(agents, 'writer'), 'b');
  for (const id of ['all', 'missing', 'cli']) assert.equal(recipientModel(agents, id), null);
});
