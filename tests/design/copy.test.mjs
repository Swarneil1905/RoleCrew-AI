import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync, statSync } from 'node:fs';
import path from 'node:path';

// UI-UX-SPEC section 6: words the owner never sees in the app.
const root = path.resolve(import.meta.dirname, '../../src/app/renderer');
const inspectorOnly = /Inspector|Trace|Handoff/;
const forbidden = [/not recorded/i, /\bleases?\b/i, /\bprojection\b/i, /\bpackets?\b/i, /Error \d{3}\b/, /\bat \S+\.(c|m)?js:\d+/];

function sources(dir) {
  return readdirSync(dir).flatMap(name => {
    const file = path.join(dir, name);
    if (statSync(file).isDirectory()) return sources(file);
    return /\.(jsx|mjs|js)$/.test(name) ? [file] : [];
  });
}

// Quoted strings and JSX text only; identifiers such as preview.packet are data keys, not copy.
function copyIn(text) {
  const strings = [...text.matchAll(/(['"`])((?:\.|(?!\1).)*?)\1/g)].map(m => m[2]).filter(s => /\s/.test(s) || /^[A-Z]/.test(s));
  const jsx = [...text.matchAll(/>([^<>{}\n]*[A-Za-z][^<>{}\n]*)</g)].map(m => m[1]);
  return [...strings, ...jsx];
}

test('visible copy avoids engine terms and raw errors', () => {
  const hits = [];
  for (const file of sources(root)) {
    if (inspectorOnly.test(path.basename(file))) continue;
    for (const line of copyIn(readFileSync(file, 'utf8')))
      for (const rule of forbidden) if (rule.test(line)) hits.push(`${path.relative(root, file)}: ${line.slice(0, 80)}`);
  }
  assert.deepEqual(hits, []);
});
