import test from 'node:test';
import assert from 'node:assert/strict';
import { budgetMeter, crewCount, fitCount, providerName } from '../../src/app/renderer/status-model.mjs';
import { navigate, restoreNavigation } from '../../src/app/renderer/navigation.js';

test('the budget meter warns from half the limit and turns to danger at 90%', () => {
  const level = spentUsd => budgetMeter({ budgetUsd: '5.00', spentUsd })?.level;
  assert.deepEqual(['0', '2.49', '2.50', '4.49', '4.50', '5.00', '6'].map(level), ['ok', 'ok', 'warning', 'warning', 'danger', 'danger', 'danger']);
  assert.equal(budgetMeter({ budgetUsd: '5.00', spentUsd: '0.84' }).label, '$0.84 / $5.00');
  assert.deepEqual(budgetMeter({ budgetUsd: '5.00', spentUsd: null }), { label: 'Price unknown / $5.00', level: 'ok', ratio: null });
  assert.equal(budgetMeter({ budgetUsd: '0', spentUsd: '0' }).label, 'Local · no charge');
  assert.equal(budgetMeter({ budgetUsd: '0', spentUsd: '0.01' }).level, 'danger');
  assert.equal(budgetMeter({}), null);
});

test('agents, writers and provider names read as the status bar shows them', () => {
  assert.equal(crewCount({ agents: [{ writes: true }, { writes: false }, { writes: false }] }), '3 agents · 1 writer');
  assert.equal(crewCount({ agents: [{ writes: false }] }), '1 agent · 0 writers');
  assert.deepEqual(['ollama', 'anthropic', 'codex', 'custom'].map(providerName), ['Ollama', 'Anthropic', 'Codex', 'custom']);
});

test('items collapse from the right and leave room for the More button', () => {
  assert.equal(fitCount([100, 100, 100], 300, 50), 3, 'everything fits without More');
  assert.equal(fitCount([100, 100, 100], 299, 50), 2);
  assert.equal(fitCount([100, 100, 100], 249, 50), 1);
  assert.equal(fitCount([100, 100, 100], 40, 50), 0);
});

test('the budget link opens the Ledger at its spend section only when it names the section', () => {
  let state = navigate(restoreNavigation('null'), { type: 'openRun', runId: 'r' });
  state = navigate(state, { type: 'selectTab', tab: 'ledger', ledgerSection: 'spend-by-agent' });
  assert.equal(state.openRuns[0].ledgerSection, 'spend-by-agent');
  state = navigate(state, { type: 'selectTab', tab: 'ledger' });
  assert.equal('ledgerSection' in state.openRuns[0], false);
});
