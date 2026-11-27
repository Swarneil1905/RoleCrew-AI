import { readFile, stat } from 'node:fs/promises';
import { test } from 'node:test';
import assert from 'node:assert/strict';

const root = new URL('../../', import.meta.url);
const read = path => readFile(new URL(path, root), 'utf8');

test('the .NET solution includes the core projects defined in the backend design', async () => {
  const projects = [
    'Domain', 'Protocol', 'EventStore', 'Policy', 'Engine', 'Runtimes', 'Runtimes.Model',
    'Runtimes.Codex', 'Runtimes.Acp', 'Runtimes.Fake', 'Workspaces', 'Registry',
    'CrewMcp', 'Vault', 'Host', 'McpShim',
  ];
  const solution = (await read('src/core/RoleCrew.sln')).replaceAll('\\', '/');
  for (const suffix of projects) {
    const name = 'RoleCrew.' + suffix;
    const path = name + '/' + name + '.csproj';
    assert.ok(solution.includes('"' + path + '"'), path + ' missing from solution');
    assert.ok((await stat(new URL('src/core/' + path, root))).isFile());
  }
});

test('a checkout contains the cross-project source and specification directories', async () => {
  for (const dir of ['src/app/main', 'src/app/preload', 'src/app/renderer', 'schema',
    'docs/adr', 'docs/specs', 'docs/plan', 'docs/research', 'evals']) {
    assert.ok((await stat(new URL(dir, root))).isDirectory(), dir);
  }
});
