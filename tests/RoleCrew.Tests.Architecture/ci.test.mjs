import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { copyFileSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { test } from 'node:test';

const root = fileURLToPath(new URL('../../', import.meta.url));

test('CI rejects a missing NuGet lock before invoking restore', () => {
  const temp = mkdtempSync(path.join(tmpdir(), 'rolecrew-lock-check-'));
  try {
    for (const dir of ['scripts', 'src/core/Fixture', 'tests']) mkdirSync(path.join(temp, dir), {recursive: true});
    copyFileSync(path.join(root, 'scripts/ci.ps1'), path.join(temp, 'scripts/ci.ps1'));
    writeFileSync(path.join(temp, 'src/core/Fixture/Fixture.csproj'), '<Project/>');
    const run = spawnSync('pwsh', ['-NoProfile', '-File', 'scripts/ci.ps1'], {cwd: temp, encoding: 'utf8'});
    assert.notEqual(run.status, 0);
    assert.match(run.stdout + run.stderr, /Missing packages.lock.json for Fixture.csproj/);
  } finally { rmSync(temp, {recursive: true, force: true}); }
});

test('CI hides successful command output and stops with diagnostics on failure', () => {
  const result = spawnSync('pwsh', ['-NoProfile', '-Command', `
    $script:calls = 0
    function npm {
      $script:calls++
      if ($script:calls -eq 1) { 'successful output'; $global:LASTEXITCODE = 0 }
      else { 'failure diagnostic'; $global:LASTEXITCODE = 23 }
    }
    & ./scripts/ci.ps1
  `], { cwd: root, encoding: 'utf8' });
  assert.notEqual(result.status, 0);
  const output = result.stdout + result.stderr;
  assert.match(output, /failure diagnostic/);
  assert.match(output, /exit 23/);
  assert.doesNotMatch(output, /successful output/);
});
