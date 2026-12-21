import { test } from 'node:test';
import assert from 'node:assert/strict';
import { buildOptions } from '../../src/app/design/model-picker.js';
import { defaultModel, effective, singleCard } from '../../src/app/renderer/newrun/new-run-model.mjs';
import { readSettings } from '../../src/app/renderer/settings-model.mjs';
import { approvalText } from '../../src/app/renderer/newrun/launch-model.mjs';
import { chatModels, notifyCatalogChange, onCatalogChange } from '../../src/app/renderer/connection-checks.mjs';

test('saved model choices refresh all mounted pickers and detach on close', () => {
  let changes = 0;
  const closeDraft = onCatalogChange(() => changes++);
  const closeCrew = onCatalogChange(() => changes++);
  notifyCatalogChange();
  assert.equal(changes, 2);
  closeDraft();
  notifyCatalogChange();
  assert.equal(changes, 3);
  closeCrew();
  notifyCatalogChange();
  assert.equal(changes, 3);
});

test('desktop defaults to cloud approval without silently opting existing profiles into Never', () => {
  assert.equal(readSettings(null).modelApproval, 'cloudOnly');
  assert.equal(readSettings('{"version":1,"askCloud":false}').modelApproval, 'cloudOnly');
  assert.equal(approvalText(true, singleCard, 'cloudOnly'), 'Cloud calls and edits');
  assert.equal(approvalText(true, singleCard, 'never'), 'Edits');
});

test('embeddings stay out of chat choices even when enabled, pinned or first in the list', () => {
  const embed = { name: 'nomic-embed-text', connectionId: 'ollama', modelId: 'nomic-embed-text', embeddingsOnly: true, enabled: true };
  const chat = { ...embed, name: 'chat', modelId: 'chat', embeddingsOnly: false };
  const models = [embed, chat];
  assert.deepEqual(chatModels(models), [chat]);
  assert.equal(defaultModel(models), chat);
  assert.equal(defaultModel([{ ...chat, location: 'cloud', supportsTools: true }, chat]), chat);
  assert.equal(buildOptions(models, [{ id: 'ollama', configured: true }], 'embed').total, 0);
  assert.equal(effective(singleCard, { [singleCard.members[0].agent]: embed }, chat, models)[0].model, null);
});
