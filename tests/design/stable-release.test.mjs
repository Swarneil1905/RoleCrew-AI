import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { test } from 'node:test';

const read = path => readFile(new URL('../../' + path, import.meta.url), 'utf8');
const { version } = JSON.parse(await read('src/app/package.json'));

test('the desktop package and both lockfile versions agree', async () => {
  const lock = JSON.parse(await read('src/app/package-lock.json'));
  assert.equal(lock.version, version);
  assert.equal(lock.packages[''].version, version);
});

test('Release Windows and the README use the current stable release notes', async () => {
  // release-windows.yml looks up the major.minor file and drops its first line.
  const series = version.split('.').slice(0, 2).join('.');
  const path = `docs/release/v${series}-notes.md`;
  const [title, ...body] = (await read(path)).split(/\r?\n/);
  assert.ok(title.startsWith(`# RoleCrew AI ${series}`), title);
  assert.ok(body.join('\n').trim(), 'The release draft needs text below the heading');
  assert.ok((await read('README.md')).includes(`href="${path}"`), path);
});
