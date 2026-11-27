const { test } = require('node:test');
const assert = require('node:assert/strict');
const { spawnSync } = require('node:child_process');
const { mkdtempSync, rmSync } = require('node:fs');
const { tmpdir } = require('node:os');
const path = require('node:path');
const { createRequire } = require('node:module');

const appRequire = createRequire(path.resolve(__dirname, '../../src/app/package.json'));

test('the desktop mounts the React page in an isolated renderer', () => {
  const electron = appRequire('electron');
  const profile = mkdtempSync(path.join(tmpdir(), 'rolecrew-desktop-'));
  try {
    const run = spawnSync(electron, [path.join(__dirname, 'smoke-main.cjs'), '--user-data-dir=' + profile], {
      timeout: 45000,
      encoding: 'utf8',
    });
    if (run.error) throw run.error;
    assert.equal(run.status, 0, run.stderr);
    assert.match(run.stdout, /RoleCrew renderer verified/);
  } finally {
    rmSync(profile, { recursive: true, force: true, maxRetries: 10, retryDelay: 150 });
  }
});
