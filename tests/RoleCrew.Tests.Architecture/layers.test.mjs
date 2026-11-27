import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtemp, mkdir, writeFile, copyFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

const core = new URL('../../src/core/', import.meta.url);
const lint = new URL('lint-renderer.mjs', import.meta.url);
async function scratch(t) {
  const dir = await mkdtemp(path.join(tmpdir(), 'rolecrew-layers-'));
  t.after(() => rm(dir, { recursive: true, force: true, maxRetries: 5 }));
  return dir;
}

test('renderer lint checks JS, TS and shared UI source with useful locations', async t => {
  const root = await scratch(t);
  await mkdir(path.join(root, 'renderer'));
  await mkdir(path.join(root, 'design'));
  await writeFile(path.join(root, 'renderer', 'App.tsx'), "import React from 'react';\nexport const view = <main/>;\n");
  const check = () => spawnSync(process.execPath, [fileURLToPath(lint), root], { encoding: 'utf8' });
  const clean = check();
  assert.equal(clean.status, 0, clean.stderr);
  const bad = [
    "import type { Stats } from 'node:fs';",
    "export * from 'net';",
    "const read = require('fs/promises');",
    "void import('electron/renderer');",
    "void import(moduleName);",
    "import ipc = require('electron');",
    "import '../preload/index.cjs';",
  ];
  await writeFile(path.join(root, 'design', 'panel.ts'), bad.join('\n'));
  const result = check();
  assert.equal(result.status, 1);
  for (let i = 1; i <= bad.length; i++)
    assert.ok(result.stderr.includes('panel.ts:' + i + ':'), result.stderr);
});

test('MSBuild enforces evaluated project references and Domain package boundaries', async t => {
  const root = await scratch(t);
  await copyFile(new URL('Directory.Build.targets', core), path.join(root, 'Directory.Build.targets'));
  const run = async (layer, refs) => {
    const name = 'RoleCrew.' + layer;
    const dir = path.join(root, name);
    await mkdir(dir, { recursive: true });
    const project = path.join(dir, name + '.csproj');
    await writeFile(project, '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>' + refs + '</Project>');
    return spawnSync('dotnet', ['msbuild', project, '-nologo', '-t:CheckRoleCrewLayers', '-p:Configuration=Release'], { encoding: 'utf8' });
  };
  const reference = target => '<ItemGroup><ProjectReference Include="../RoleCrew.' + target + '/RoleCrew.' + target + '.csproj" /></ItemGroup>';
  for (const [layer, dep] of [['Engine', 'Runtimes'], ['Runtimes.Model', 'Vault'], ['Runtimes.Acp', 'Runtimes']]) {
    const result = await run(layer, reference(dep));
    assert.equal(result.status, 0, result.stdout + result.stderr);
  }
  const vendor = await run('Runtimes.Model', '<ItemGroup><Reference Include="Vendor"><HintPath>../RoleCrew.Cache/Vendor.dll</HintPath></Reference></ItemGroup>');
  assert.equal(vendor.status, 0, vendor.stdout + vendor.stderr);
  for (const [layer, refs, expected] of [
    ['Domain', '<ItemGroup Condition="\'$(Configuration)\' == \'Release\'"><PackageReference Include="Microsoft.Data.Sqlite" Version="10.0.0"/></ItemGroup>', 'Microsoft.Data.Sqlite'],
    ['Domain', '<ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App"/></ItemGroup>', 'Microsoft.AspNetCore.App'],
    ['Runtimes.Acp', reference('Engine'), 'RoleCrew.Engine'],
    ['Engine', reference('Runtimes.Model'), 'RoleCrew.Runtimes.Model'],
    ['Runtimes.Codex', '<ItemGroup><Reference Include="RoleCrew.Engine"/></ItemGroup>', 'RoleCrew.Engine'],
    ['Runtimes.Fake', '<ItemGroup><ProjectReference Include="../other/RoleCrew.Runtimes.csproj"/></ItemGroup>', 'other'],
  ]) {
    const result = await run(layer, refs);
    assert.notEqual(result.status, 0);
    assert.match(result.stdout, /RCARCH/);
    assert.ok(result.stdout.includes(expected), result.stdout);
  }
});

test('compiled checks catch framework I/O and transitive use of another RoleCrew assembly', async t => {
  const root = await scratch(t);
  const inspector = fileURLToPath(new URL('RoleCrew.LayerCheck.csproj', import.meta.url));
  const build = (...args) => spawnSync('dotnet', args, { encoding: 'utf8' });
  const tool = build('build', inspector, '-c', 'Release', '-v:q', '-m:1');
  assert.equal(tool.status, 0, tool.stdout + tool.stderr);
  const checker = path.join(path.dirname(inspector), 'bin', 'Release', 'net10.0', 'RoleCrew.LayerCheck.dll');
  const compile = async (name, body, refs = []) => {
    const folder = path.join(root, name);
    await mkdir(folder);
    const project = path.join(folder, name + '.csproj');
    await writeFile(project, '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup>' +
      refs.map(ref => '<ProjectReference Include="../' + ref + '/' + ref + '.csproj"/>').join('') + '</ItemGroup></Project>');
    await writeFile(path.join(folder, 'Example.cs'), body);
    const compiled = build('build', project, '-c', 'Release', '-v:q', '-m:1');
    assert.equal(compiled.status, 0, compiled.stdout + compiled.stderr);
    return path.join(folder, 'bin', 'Release', 'net10.0', name + '.dll');
  };
  const domain = await compile('RoleCrew.Domain', 'public class Value { public bool Exists(string p) => System.IO.File.Exists(p); } namespace RoleCrew.Domain { public enum RuntimeKind { Fake } }');
  const result = build(checker, domain, 'RoleCrew.Domain');
  assert.equal(result.status, 1);
  assert.match(result.stderr, /RCARCH006.*System.IO.File/);
  await compile('RoleCrew.Runtimes', 'public class Contract { }', ['RoleCrew.Domain']);
  const adapter = await compile('RoleCrew.Runtimes.Fake', 'public class Adapter { public Value Get() => new(); }', ['RoleCrew.Runtimes']);
  const leak = build(checker, adapter, 'RoleCrew.Runtimes.Fake', 'RoleCrew.Runtimes');
  assert.equal(leak.status, 1);
  assert.match(leak.stderr, /RCARCH007.*RoleCrew.Domain/);
  const kindAdapter = await compile('RoleCrew.Runtimes.Codex', 'public class Adapter { public RoleCrew.Domain.RuntimeKind Kind => RoleCrew.Domain.RuntimeKind.Fake; }', ['RoleCrew.Runtimes']);
  const contractKind = build(checker, kindAdapter, 'RoleCrew.Runtimes.Codex', 'RoleCrew.Runtimes');
  assert.equal(contractKind.status, 0, contractKind.stdout + contractKind.stderr);

  // Exercise the same MSBuild target as CI, including how it renders the error.
  const targets = fileURLToPath(new URL('Directory.Build.targets', core));
  const fixtureProject = path.join(root, 'RoleCrew.Domain', 'RoleCrew.Domain.csproj');
  const audit = build('build', fixtureProject, '-c', 'Release', '-t:AuditRoleCrewAssembly', '--no-restore', '-v:q',
    '-p:CustomAfterMicrosoftCommonTargets=' + targets);
  assert.notEqual(audit.status, 0);
  assert.match(audit.stdout + audit.stderr, /error RCARCH006:.*System.IO.File/);
});
