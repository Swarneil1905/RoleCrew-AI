import assert from 'node:assert/strict';
import { readFile, readdir } from 'node:fs/promises';
import { execFileSync } from 'node:child_process';
import { test } from 'node:test';

const app = new URL('../../src/app/', import.meta.url);
const tokens = JSON.parse(await readFile(new URL('design/tokens.json', app), 'utf8'));
test('screen styles and components use palette tokens', async () => {
  for (const directory of ['renderer/', 'design/']) {
    const files = await readdir(new URL(directory, app), { recursive: true });
    for (const file of files.filter(name => /\.(?:css|jsx?|tsx?)$/.test(name) && name !== 'tokens.css')) {
      const source = await readFile(new URL(directory + file.replaceAll('\\', '/'), app), 'utf8');
      assert.doesNotMatch(source, /#[\da-f]{3,8}\b|\b(?:rgba?|hsla?|oklch|oklab)\s*\(/i, file);
    }
  }
});
// WCAG 2.2 relative luminance uses linearized sRGB, not HSL lightness.
function luminance(hex) {
  const channels = hex.slice(1).match(/../g).map(value => {
    const srgb = parseInt(value, 16) / 255;
    return srgb <= 0.04045 ? srgb / 12.92 : ((srgb + 0.055) / 1.055) ** 2.4;
  });
  return channels[0] * 0.2126 + channels[1] * 0.7152 + channels[2] * 0.0722;
}
function contrast(a, b) {
  const values = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (values[0] + 0.05) / (values[1] + 0.05);
}
const backgrounds = ['bg.chrome', 'bg.app', 'bg.sidebar', 'bg.surface', 'bg.field', 'bg.raised', 'bg.control',
  'bg.muted', 'bg.hover', 'bg.pressed', 'bg.selected'];
const text = ['text.primary', 'text.body', 'text.secondary', 'text.muted', 'accent', 'accent.text',
  'state.waiting', 'state.waiting-text', 'state.success', 'state.success-text', 'state.danger', 'state.idle'];
for (const [theme, colors] of Object.entries(tokens.themes)) {
  test(`${theme}: normal text, metadata, links and states pass AA on all supported surfaces`, () => {
    for (const fg of text) for (const bg of backgrounds) {
      const ratio = contrast(colors[fg], colors[bg]);
      assert.ok(ratio >= 4.5, `${fg} on ${bg}: ${ratio.toFixed(3)}:1`);
    }
    for (const bg of ['accent.solid', 'accent.solid-hover', 'accent.solid-active']) {
      assert.ok(contrast(colors['text.on-accent'], colors[bg]) >= 4.5, bg);
    }
    for (const kind of ['add', 'del']) {
      assert.ok(contrast(colors[`diff.${kind}.text`], colors[`diff.${kind}.bg`]) >= 4.5);
    }
  });
  test(`${theme}: control borders and focus indicators pass non-text AA`, () => {
    for (const fg of ['border.control', 'accent']) for (const bg of backgrounds) {
      assert.ok(contrast(colors[fg], colors[bg]) >= 3, `${fg} on ${bg}`);
    }
  });
  test(`${theme}: status palette differs in luminance as well as hue`, () => {
    const states = ['state.idle', 'accent', 'state.danger', 'state.success', 'state.waiting'];
    const values = states.map(state => luminance(colors[state]));
    for (let i = 0; i < values.length; i++) for (let j = i + 1; j < values.length; j++) {
      assert.ok(Math.abs(values[i] - values[j]) >= 0.005, `${states[i]} and ${states[j]}`);
    }
  });
}
test('themes export identical semantic keys and share the canonical scale', () => {
  assert.deepEqual(Object.keys(tokens.themes.dark), Object.keys(tokens.themes.light));
  assert.deepEqual(Object.entries(tokens.shared).filter(([name]) => name.startsWith('space.')).map(([, value]) => value),
    ['2px', '4px', '8px', '12px', '16px', '20px', '24px', '32px']);
  assert.equal(tokens.shared['type.body.size'], '14px');
  assert.equal(tokens.shared['type.body.line-height'], '20px');
  assert.equal(tokens.shared['type.body.weight'], '450');
  assert.equal(tokens.shared['radius.control'], '8px');
  assert.equal(tokens.shared['radius.popover'], '10px');
  assert.equal(tokens.shared['radius.region'], '0px');
});
test('generated CSS is current and the normal renderer loads it under CSP', async () => {
  execFileSync(process.execPath, ['scripts/generate-tokens.mjs', '--check'], { cwd: app });
  const html = await readFile(new URL('renderer/index.html', app), 'utf8');
  const jsx = await readFile(new URL('renderer/index.jsx', app), 'utf8');
  const styles = await readFile(new URL('design/styles.css', app), 'utf8');
  assert.match(html, /style-src 'self'/);
  assert.match(html, /href="\.\.\/dist\/renderer.css"/);
  assert.match(jsx, /import '\.\.\/design\/styles.css'/);
  assert.match(styles, /@import '.\/tokens.css'/);
  assert.match(styles, /prefers-reduced-motion: reduce/);
});

// v0.3 (RD-02): tokens.json holds exactly the table in docs/design/mockups/v0.3/README.md, so the app and the targets share one palette.
const readme = await readFile(new URL('../../docs/design/mockups/v0.3/README.md', import.meta.url), 'utf8');
function table(heading) {
  const section = readme.split('\n### ').find(part => part.startsWith(heading));
  assert.ok(section, `README has a "${heading}" table`);
  return [...section.matchAll(/^\| `([^`]+)` \| `([^`]+)` \|(?: `([^`]+)` \|)?$/gm)].map(([, name, a, b]) => ({ name, a, b }));
}
test('v0.3: every theme color and tint equals the target table', () => {
  const rows = [...table('Color'), ...table('Tints')];
  assert.ok(rows.length >= 50);
  assert.deepEqual(Object.keys(tokens.themes.dark).sort(), rows.map(row => row.name).sort(), 'no token outside the table, none missing');
  for (const { name, a, b } of rows) {
    assert.equal(tokens.themes.dark[name], a, `dark ${name}`);
    assert.equal(tokens.themes.light[name], b, `light ${name}`);
  }
});
test('v0.3: shape, type, shadow and motion tokens equal the target table', () => {
  const rows = table('Shape');
  assert.ok(rows.length >= 25, `the Shape table has ${rows.length} rows; the parser may have missed it`);
  for (const { name, a } of rows) assert.equal(tokens.shared[name], a, name);
});
test('components use radius tokens, never a fixed pixel radius', async () => {
  for (const directory of ['renderer/', 'design/']) {
    const files = await readdir(new URL(directory, app), { recursive: true });
    for (const file of files.filter(name => /\.(?:css|jsx?|tsx?)$/.test(name) && name !== 'tokens.css')) {
      const source = await readFile(new URL(directory + file.replaceAll('\\', '/'), app), 'utf8');
      for (const [, value] of source.matchAll(/(?:border(?:-[a-z]+)*-radius|border\w*Radius)\s*:\s*([^;}\n]+)/g)) {
        if (value.includes('calc(')) continue; // arithmetic on a token, such as calc(var(--radius-md) - 1px)
        assert.doesNotMatch(value, /(?<![\w.-])(?:[1-9]\d*|\d*\.\d+)(?:px|r?em)?\b(?!%)/, `${file}: ${value.trim()}`);
      }
    }
  }
});
test('the bundled fonts are the only fonts', async () => {
  const styles = await readFile(new URL('design/styles.css', app), 'utf8');
  assert.match(styles, /font-family: Inter;\s*src: url\('\.\/fonts\/inter-latin-wght-normal\.woff2'\)/);
  assert.match(styles, /font-family: 'JetBrains Mono';\s*src: url\('\.\/fonts\/jetbrains-mono-latin-wght-normal\.woff2'\)/);
  assert.doesNotMatch(styles, /fonts\.googleapis|@import url\(http/);
});
