import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, readFileSync, writeFileSync, existsSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { openDiagnostics } from '../../src/app/main/diagnostics.cjs';

test('diagnostics require opt-in, persist bounded counts, and delete the report on opt-out', t => {
  const profile = mkdtempSync(path.join(tmpdir(), 'rolecrew-diag-'));
  t.after(() => rmSync(profile, {recursive:true,force:true}));
  const file = path.join(profile,'diagnostics-v1.json');
  let d = openDiagnostics(profile, '0.1.0-beta.1');
  d.coreReconnect(); d.rendererGone('crashed'); d.close();
  assert.deepEqual(d.snapshot(),{enabled:false});
  assert.equal(existsSync(file), false);
  d = openDiagnostics(profile, '0.1.0-beta.1');
  d.setEnabled(true);
  d.rendererGone('clean-exit'); d.rendererGone('crashed'); d.coreReconnect();
  d = openDiagnostics(profile, '0.1.0-beta.1'); // Prior process never reached will-quit.
  assert.deepEqual(d.snapshot().report,{version:'0.1.0-beta.1',sessions:2,uncleanExits:1,rendererFailures:1,coreReconnects:1});
  d.close();
  d = openDiagnostics(profile, '0.1.0-beta.1');
  assert.equal(d.snapshot().report.uncleanExits,1);
  assert.throws(() => d.setEnabled('true'));
  d.setEnabled(false); d.coreReconnect(); d.close();
  assert.equal(existsSync(file), false);
  assert.deepEqual(openDiagnostics(profile, '0.1.0-beta.1').snapshot(),{enabled:false});
});

test('active reports allowlist counters; corrupt and unconfirmed opt-ins fail closed', t => {
  const profile = mkdtempSync(path.join(tmpdir(), 'rolecrew-diag-'));
  t.after(() => rmSync(profile,{recursive:true,force:true}));
  const file = path.join(profile, 'diagnostics-v1.json');
  const d = openDiagnostics(profile,'0.1.0'); d.setEnabled(true); d.close();
  const saved = JSON.parse(readFileSync(file,'utf8'));
  writeFileSync(file,JSON.stringify({...saved,prompt:'SECRET',rendererFailures:'SECRET'}));
  const revived = openDiagnostics(profile,'0.1.0');
  assert.equal(revived.snapshot().report.rendererFailures,0);
  assert.ok(!readFileSync(file,'utf8').includes('SECRET'));
  for (const data of ['{', '{"enabled":"true"}', 'null']) {
    writeFileSync(file,data);
    assert.deepEqual(openDiagnostics(profile,'0.1.0').snapshot(),{enabled:false});
  }
});
