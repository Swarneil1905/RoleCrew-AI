const { test } = require('node:test');
const assert = require('node:assert/strict');
const { spawnSync } = require('node:child_process');
const { mkdtempSync, rmSync } = require('node:fs');
const { tmpdir } = require('node:os');
const path = require('node:path');
const { createRequire } = require('node:module');
const appRequire = createRequire(path.resolve(__dirname, '../../src/app/package.json'));
test('Workbench keyboard, resizing, persistence, preview and controls work in isolated Electron', () => {
  const profile = mkdtempSync(path.join(tmpdir(), 'rolecrew-workbench-'));
  try {
    const run = spawnSync(appRequire('electron'), [path.join(__dirname, 'workbench-main.cjs'), '--user-data-dir=' + profile], { timeout: 40000, encoding: 'utf8' });
    if (run.error) throw run.error;
    assert.equal(run.status, 0, run.stderr);
    assert.match(run.stdout, /Workbench interactions verified/);
  } finally { rmSync(profile, { recursive: true, force: true, maxRetries: 10, retryDelay: 150 }); }
});
