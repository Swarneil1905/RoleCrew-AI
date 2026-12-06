import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { test } from 'node:test';
import { cliAgents, cliRows } from '../../src/app/renderer/models/cli-agents-model.mjs';
import { providerMarks } from '../../src/app/design/ProviderMark.js';

const check = (name, status, detail = '1.0.0') => ({ name, available: status !== 'missing', detail, status, fix: '' });

test('rows follow system.checks: ready, missing, needs sign-in, or not checked', () => {
  const rows = cliRows([check('Claude Code', 'found', '2.1.0 (Claude Code)'), check('Codex', 'missing', 'Not found on PATH'), check('Gemini CLI', 'needs_sign_in')]);
  assert.deepEqual(rows.map(r => [r.id, r.state, r.label]), [['claude-code', 'ready', 'Ready'], ['codex', 'missing', 'Not installed'], ['gemini-cli', 'needs-sign-in', 'Needs sign-in']]);
  assert.equal(rows[0].version, '2.1.0 (Claude Code)');
  assert.equal(rows[1].version, '', 'no version for a missing CLI');
  assert.deepEqual(cliRows(undefined).map(r => r.state), ['unknown', 'unknown', 'unknown']);
});

test('every CLI has a mark, an https install page the main process may open and a sign-in command', () => {
  const require = createRequire(import.meta.url);
  const { allowed, openAllowed } = require('../../src/app/main/external-links.cjs');
  for (const agent of cliAgents) {
    assert.ok(providerMarks[agent.id], agent.id);
    assert.ok(allowed.has(agent.install), agent.install);
    assert.match(agent.signIn, /^[a-z]+( [a-z]+)*$/);
  }
  assert.equal(allowed.size, cliAgents.length);
  const opened = [];
  assert.deepEqual(openAllowed('https://evil.example/x', url => opened.push(url)), { action: 'deny' });
  openAllowed(cliAgents[0].install, url => opened.push(url));
  assert.deepEqual(opened, [cliAgents[0].install]);
});
