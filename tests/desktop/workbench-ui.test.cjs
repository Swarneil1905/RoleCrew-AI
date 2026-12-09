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

test('crew setup rehearses a draft and saves the project definition through the live core', () => {
  const repository = mkdtempSync(path.join(tmpdir(), 'rolecrew-setup-'));
  const fs = require('node:fs');
  try {
    const library = path.join(repository, '.rolecrew');
    fs.mkdirSync(path.join(library, 'agents'), { recursive: true });
    fs.mkdirSync(path.join(library, 'crews'));
    for (const id of ['setup-lead', 'setup-analyst', 'setup-reviewer']) {
      fs.writeFileSync(path.join(library, 'agents', id + '.md'), `---\nname: ${id}\ndescription: Test participant\n${id === 'setup-reviewer' ? 'model: custom-model\n' : ''}---\n`);
    }
    // The complete Markdown library exceeds one pipe frame. Setup only needs its identifiers.
    for (let index = 0; index < 5; index++) {
      const id = 'setup-reference-' + index;
      fs.writeFileSync(path.join(library, 'agents', id + '.md'), `---\nname: ${id}\ndescription: Reference material\n---\n` + 'r'.repeat(220000));
    }
    const yaml = '# Keep this comment\nname: setup-test\nmode: delegation\nmain: {agent: setup-lead, access: write}\nsubagents: [{agent: setup-analyst}]\n';
    const crewPath = path.join(library, 'crews', 'setup-test.yaml');
    fs.writeFileSync(crewPath, yaml);
    const run = spawnSync(appRequire('electron'), [path.join(__dirname, 'crew-setup-main.cjs'), '--user-data-dir=' + path.join(repository, 'profile')], {
      cwd: repository, timeout: 60000, encoding: 'utf8'
    });
    if (run.error) throw run.error;
    assert.equal(run.status, 0, run.stderr + run.stdout);
    assert.match(run.stdout, /Crew setup verified/);
    assert.match(fs.readFileSync(crewPath, 'utf8'), /Keep this comment/);
    assert.equal(fs.readdirSync(path.join(library, 'crews')).length, 1);
  } finally { rmSync(repository, { recursive: true, force: true, maxRetries: 10, retryDelay: 150 }); }
});

test('briefing evidence and acceptance are bound to the selected draft', () => {
  const profile = mkdtempSync(path.join(tmpdir(), 'rolecrew-briefing-'));
  try {
    const check = spawnSync(appRequire('electron'), [path.join(__dirname,'briefing-main.cjs'), '--user-data-dir=' + profile], {timeout:40000,encoding:'utf8'});
    if (check.error) throw check.error;
    assert.equal(check.status,0,check.stderr);
    assert.match(check.stdout,/Briefing review verified/);
  } finally { rmSync(profile,{recursive:true,force:true,maxRetries:10,retryDelay:150}); }
});
