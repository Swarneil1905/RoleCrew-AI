import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { test } from 'node:test';
import { runTitle } from '../../src/app/renderer/layouts/native-model.mjs';
import { templateCard } from '../../src/app/renderer/home/home-model.mjs';
import { buildOptions } from '../../src/app/design/model-picker.js';

test('a run title is the first line of the goal in sentence case, cut at 80 characters (UI-47)', () => {
  assert.equal(runTitle('fix the CSV import\nthen add a test'), 'Fix the CSV import');
  assert.equal(runTitle('  compare warehouse returns '), 'Compare warehouse returns');
  assert.equal(runTitle('Already fine, API stays API'), 'Already fine, API stays API');
  assert.equal(runTitle('\n\nfix the header'), 'Fix the header', 'a blank first line is skipped');
  assert.equal(runTitle('iPhone export fails'), 'iPhone export fails');
  assert.equal(runTitle('macOS build'), 'macOS build');
  assert.equal(runTitle('3 rows are missing'), '3 rows are missing');
  assert.equal(runTitle('"quoted" goal'), '"quoted" goal');
  assert.equal(runTitle(''), '');
  assert.equal(runTitle(undefined), '');
  const long = runTitle('a'.repeat(200));
  assert.equal(long.length, 80);
  assert.ok(long.endsWith('…'));
  assert.equal(Array.from(runTitle('x'.repeat(78) + '😀😀😀')).length, 80, 'counts characters, not UTF-16 units');
  assert.ok(!/[\ud800-\udbff]…$/.test(runTitle('x'.repeat(78) + '😀😀😀')), 'no half emoji before the ellipsis');
  assert.equal(runTitle('b'.repeat(80)), 'B' + 'b'.repeat(79), 'exactly 80 characters is kept whole');
});

const folder = new URL('../../src/core/RoleCrew.Registry/Templates/crews/', import.meta.url);
test('each built-in template card is built from its crew file, so it counts the same agents (UI-47)', () => {
  const files = readdirSync(folder).filter(name => name.endsWith('.yaml'));
  assert.ok(files.length >= 3);
  for (const name of files) {
    const yaml = readFileSync(new URL(name, folder), 'utf8');
    const card = templateCard(name.replace('.yaml', ''), { yaml });
    const subagents = yaml.split('subagents:')[1].split('\n').filter(line => /^\s+- agent:/.test(line)).length;
    assert.equal(card.agents, 1 + subagents, name);
    assert.equal(card.blurb, yaml.match(/^description: (.+)$/m)[1], name);
  }
  assert.equal(templateCard('mine', { yaml: 'name: mine\nmode: huddle\nmain: { agent: a }\nsubagents: [{ agent: b }]\n' }).blurb, 'A saved crew.',
    'a crew with no description says so instead of guessing');
  assert.equal(templateCard('bug-fix', { yaml: ': nope' }).name, 'Bug fix');
  assert.equal(templateCard('broken', { yaml: ': nope' }).agents, 0);
});

test('a model with no known context window says what is unknown (UI-47)', () => {
  const model = { modelId: 'm', name: 'm', connectionId: 'ollama', provider: 'ollama', location: 'local', contextWindow: null, enabled: true };
  const [group] = buildOptions([model], [{ id: 'ollama', name: 'Ollama', configured: true }]).groups;
  assert.equal(group.options[0].context, 'Context unknown');
});

test('the Review and Agents screens carry no eyebrow label that repeats their heading (UI-47)', () => {
  for (const name of ['ReviewInbox.jsx', 'AgentsView.jsx'])
    assert.ok(!readFileSync(new URL('../../src/app/renderer/' + name, import.meta.url), 'utf8').includes('className="eyebrow"'), name);
});
