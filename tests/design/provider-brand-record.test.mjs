import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { test } from 'node:test';

const marks = new URL('../../src/app/brand/providers/', import.meta.url);
const record = readFileSync(new URL('../../docs/design/brand/providers.md', import.meta.url), 'utf8');

// Every file in the marks folder, as provider/file.
const assets = readdirSync(marks, { withFileTypes: true }).filter(entry => entry.isDirectory())
  .flatMap(dir => readdirSync(new URL(dir.name + '/', marks)).map(file => dir.name + '/' + file));

const rows = record.split('\n').filter(line => line.startsWith('| `')).map(line => line.split('|').slice(1, -1).map(cell => cell.trim()));

test('every file in the provider marks folder has a row in docs/design/brand/providers.md (UI-48)', () => {
  assert.ok(assets.length >= 8, 'found the marks');
  for (const asset of assets) assert.ok(rows.some(row => row[0] === '`' + asset + '`'), asset + ' has no entry in providers.md');
});

test('each row names a source URL, a guideline, the date checked and the allowed use (UI-48)', () => {
  for (const [file, source, guideline, checked, use] of rows) {
    assert.match(source, /^https:\/\//, file + ' source');
    assert.match(guideline, /^(https:\/\/|None published)/, file + ' guideline');
    assert.match(checked, /^\d{4}-\d{2}-\d{2}$/, file + ' date');
    assert.ok(use.length > 10, file + ' allowed use');
  }
  for (const row of rows) assert.ok(assets.includes(row[0].replaceAll('`', '')), row[0] + ' is listed but the file is gone');
});
