import test from 'node:test';
import assert from 'node:assert/strict';
import { defaultRecipient, hintFor, postParams, recipients } from '../../src/app/renderer/composer-model.mjs';

const agents = [{ agentId: 'lead', name: 'Analyst' }, { agentId: 'reviewer', name: 'Reviewer' }];

test('the composer addresses the main agent unless you pick someone else (UI-44)', () => {
  assert.equal(defaultRecipient(agents), 'lead');
  assert.equal(defaultRecipient([]), 'all', 'a run with no recorded agents can only be addressed as a whole');
  assert.deepEqual(recipients(agents).map(option => option.value), ['all', 'lead', 'reviewer']);
  assert.equal(hintFor(defaultRecipient(agents), agents), 'Lead reads this before its next step.');
  assert.deepEqual(postParams('r', defaultRecipient(agents), ' hi '), { runId: 'r', to: ['lead'], text: 'hi' });
});
