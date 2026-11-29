import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readdir, readFile } from 'node:fs/promises';

test('renderer sources stay within 250 lines and 160 characters per line', async () => {
  const root = new URL('../../src/app/renderer/', import.meta.url);
  const violations = [];
  for (const name of await readdir(root, { recursive: true })) {
    if (!/\.(?:[cm]?jsx?|css|html)$/.test(name)) continue;
    const source = await readFile(new URL(name.replaceAll('\\', '/'), root), 'utf8');
    const lines = source.trimEnd().split(/\r?\n/);
    if (lines.length > 250) violations.push(name + ' exceeds 250 lines');
    lines.forEach((line, index) => {
      if (line.length > 160) violations.push(name + ':' + (index + 1) + ' exceeds 160 characters');
    });
  }
  assert.deepEqual(violations, []);
});
