import assert from 'node:assert/strict';
import { test } from 'node:test';
import { readdir, readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const renderer = fileURLToPath(new URL('../../src/app/renderer/', import.meta.url));
const banned = /not .* yet|Recorded now|coming soon/i;

// A control ships only with the behaviour behind it, so no caption may apologise for a missing feature (ANTI-SLOP rule 1).
test('no renderer string apologises for a feature that is not wired', async () => {
  const hits = [];
  for (const entry of await readdir(renderer, { recursive: true, withFileTypes: true })) {
    if (!entry.isFile() || !/\.(jsx?|mjs)$/.test(entry.name)) continue;
    const lines = (await readFile(path.join(entry.parentPath, entry.name), 'utf8')).split('\n');
    lines.forEach((line, i) => { if (banned.test(line)) hits.push(entry.name + ':' + (i + 1) + ' ' + line.trim()); });
  }
  assert.deepEqual(hits, []);
});
