import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { test } from 'node:test';
import { createRequire } from 'node:module';
import { ProviderMark, markFor, providerMarks } from '../../src/app/design/ProviderMark.js';

const require = createRequire(new URL('../../src/app/package.json', import.meta.url));
const { renderToStaticMarkup } = require('react-dom/server');
const root = new URL('../../', import.meta.url);
const read = path => readFile(new URL(path, root), 'utf8');

const ids = ['ollama', 'openai', 'anthropic', 'gemini', 'openrouter', 'deepseek', 'kimi', 'claude-code', 'codex', 'gemini-cli'];

test('every provider and CLI agent has a mark with a name and a two letter monogram', () => {
  assert.deepEqual(Object.keys(providerMarks), ids);
  for (const id of ids) {
    const { name, monogram } = providerMarks[id];
    assert.ok(name.length > 1, id);
    assert.match(monogram, /^[A-Za-z]{2}$/, id);
  }
  assert.equal(providerMarks.openai.name, 'OpenAI');
  assert.equal(providerMarks.anthropic.name, 'Anthropic');
  assert.equal(providerMarks.kimi.name, 'Kimi');
});

test('marks render at 16, 20 and 24px and refuse other sizes or unknown providers', () => {
  for (const id of ids) {
    for (const size of [16, 20, 24]) {
      const html = renderToStaticMarkup(ProviderMark({ provider: id, size }));
      assert.match(html, new RegExp(`data-size="${size}"`), `${id} ${size}`);
    }
  }
  assert.match(renderToStaticMarkup(ProviderMark({ provider: 'openai' })), /data-size="20"/);
  assert.throws(() => ProviderMark({ provider: 'openai', size: 18 }), /16, 20 or 24/);
  assert.throws(() => ProviderMark({ provider: 'nope' }), /Unknown provider/);
});

test('a mark has an accessible name unless the name is already beside it', () => {
  const named = ProviderMark({ provider: 'openai' });
  assert.equal(named.props.role, 'img');
  assert.equal(named.props['aria-label'], 'OpenAI');
  assert.equal(named.props['aria-hidden'], undefined);
  const plain = ProviderMark({ provider: 'anthropic', decorative: true });
  assert.equal(plain.props['aria-hidden'], 'true');
  assert.equal(plain.props.role, undefined);
  assert.equal(plain.props['aria-label'], undefined);
});

test('a mark is a neutral tile that never draws a look-alike', () => {
  const html = renderToStaticMarkup(ProviderMark({ provider: 'openai' }));
  assert.doesNotMatch(html, /<svg|<img|<path/);
  assert.match(html, />OA</);
  assert.match(html, /data-provider="openai"/);
});

test('OpenRouter models show the underlying provider with a via label', () => {
  assert.deepEqual(markFor('openrouter', 'anthropic/claude-3.5-sonnet'), { provider: 'anthropic', via: 'OpenRouter' });
  assert.deepEqual(markFor('openrouter', 'openai/gpt-4o-mini'), { provider: 'openai', via: 'OpenRouter' });
  assert.deepEqual(markFor('openrouter', 'google/gemini-pro'), { provider: 'gemini', via: 'OpenRouter' });
  assert.deepEqual(markFor('openrouter', 'moonshotai/kimi-k2'), { provider: 'kimi', via: 'OpenRouter' });
  assert.deepEqual(markFor('openrouter', 'deepseek/deepseek-chat'), { provider: 'deepseek', via: 'OpenRouter' });
  // A vendor with no mark, or the router itself, shows the OpenRouter mark and no via label.
  assert.deepEqual(markFor('openrouter', 'vendor/free-model:free'), { provider: 'openrouter', via: null });
  assert.deepEqual(markFor('openrouter', 'openrouter/auto'), { provider: 'openrouter', via: null });
  assert.deepEqual(markFor('openai', 'gpt-4o-mini'), { provider: 'openai', via: null });
  assert.equal(markFor('some-future-provider', 'm'), null);

  const html = renderToStaticMarkup(ProviderMark({ provider: 'anthropic', via: 'OpenRouter' }));
  assert.match(html, /via OpenRouter/);
  assert.match(html, /aria-label="Anthropic via OpenRouter"/);
});

test('every mark has a NOTICE entry and the styles use tokens only', async () => {
  const notice = await read('src/app/brand/providers/NOTICE.md');
  for (const id of ids) assert.match(notice, new RegExp(`^## ${providerMarks[id].name} \\(${id}\\)$`, 'm'), id);
  assert.equal(notice.match(/^Status: /gm)?.length, ids.length, 'each entry states whether an official mark is bundled');
  const css = await read('src/app/design/styles.css');
  const block = css.slice(css.indexOf('.provider-mark'));
  assert.ok(block.length > 0, 'styles for .provider-mark');
  assert.match(block, /var\(--bg-raised\)/);
  assert.match(block, /var\(--text-secondary\)/);
  assert.doesNotMatch(block.slice(0, block.indexOf('}') + 1), /#[0-9a-fA-F]{3,8}\b/);
});
