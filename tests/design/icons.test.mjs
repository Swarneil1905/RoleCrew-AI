import assert from 'node:assert/strict';
import { readFile, readdir } from 'node:fs/promises';
import { test } from 'node:test';
import { createRequire } from 'node:module';
import { Icon } from '../../src/app/design/Icon.js';

const require = createRequire(new URL('../../src/app/package.json', import.meta.url));
const { renderToStaticMarkup } = require('react-dom/server');

const root = new URL('../../', import.meta.url);
const read = path => readFile(new URL(path, root), 'utf8');

test('shared icons have one outline style and are decorative by default', async () => {
  const icon = Icon({ name: 'runs' });
  assert.equal(icon.type, 'svg');
  assert.equal(icon.props.width, 16);
  assert.equal(icon.props.height, 16);
  assert.equal(icon.props.strokeWidth, 1.5);
  assert.equal(icon.props.stroke, 'currentColor');
  assert.equal(icon.props['aria-hidden'], 'true');
  assert.equal(icon.props.focusable, 'false');
  assert.equal(icon.props.role, undefined);
  assert.match(renderToStaticMarkup(icon), /aria-hidden="true"/);
});

test('meaningful icons have an accessible name and stay out of tab order', async () => {
  const icon = Icon({ name: 'failed', size: 20, label: 'Failed' });
  assert.equal(icon.props.width, 20);
  assert.equal(icon.props.role, 'img');
  assert.equal(icon.props['aria-label'], 'Failed');
  assert.equal(icon.props['aria-hidden'], undefined);
  assert.equal(icon.props.focusable, 'false');
  assert.throws(() => Icon({ name: 'failed', label: '' }), /nonempty label/);
  assert.throws(() => Icon({ name: 'missing' }), /Unknown icon/);
  assert.throws(() => Icon({ name: 'runs', size: 24 }), /16 or 20/);
});

test('navigation and run states use the same family', async () => {
  const { iconPaths } = await import(new URL('../../src/app/design/iconPaths.js', import.meta.url));
  for (const name of ['runs', 'crews', 'agents', 'review', 'connections', 'settings',
    'idle', 'thinking', 'working', 'waiting', 'blocked', 'stopped', 'done', 'failed']) {
    assert.ok(iconPaths[name]?.length, name);
  }
});

test('agent states retain their distinct shapes without color', () => {
  const svg = name => renderToStaticMarkup(Icon({ name }));
  assert.match(svg('idle'), /<circle[^>]+>/);
  assert.doesNotMatch(svg('idle'), /<circle[^>]*fill="currentColor"/);
  assert.match(svg('working'), /<circle[^>]*fill="currentColor"/);
  assert.match(svg('waiting'), /M13\.73 4.*l-8 14.*h16/);
  assert.match(svg('blocked'), /<rect[^>]*width="18"[^>]*height="18"/);
  // Stopped is a stop sign in a circle, so it cannot be read as an empty checkbox.
  assert.match(svg('stopped'), /<circle[^>]*r="10"[\s\S]*<rect[^>]*width="6"/);
});

test('application screens contain no ad hoc SVG or emoji icons', async () => {
  // The crew canvas draws its edges as SVG paths between cards. They are connectors, not icons, and carry no glyphs.
  const connectors = new Set(['src/app/renderer/crew/CrewCanvas.jsx']);
  async function check(dir) {
    for (const entry of await readdir(new URL(dir, root), { withFileTypes: true })) {
      const path = `${dir}/${entry.name}`;
      if (entry.isDirectory()) await check(path);
      else if (/\.[cm]?[jt]sx?$/.test(entry.name)) {
        const source = await read(path);
        if (connectors.has(path)) {
          assert.equal(source.match(/<svg\b/g).length, 1, path + ' draws one SVG, the edges');
          assert.match(source, /<svg className="crew-edges" aria-hidden="true">/, path);
        } else assert.doesNotMatch(source, /<svg\b|createElement\(['"]svg['"]/i, path);
        assert.doesNotMatch(source, /\p{Extended_Pictographic}/u, path);
      }
    }
  }
  await check('src/app/renderer');
});

test('the upstream notices and component guidance are retained', async () => {
  const notice = await read('src/app/design/LUCIDE-LICENSE.txt');
  const guide = await read('src/app/design/ICONS.md');
  assert.match(notice, /ISC License/);
  assert.match(notice, /Copyright \(c\) 2026 Lucide Icons and Contributors/);
  assert.match(notice, /The MIT License.*for the icons listed above/s);
  assert.match(guide, /Keep that notice in packaged distributions/);
  assert.match(guide, /aria-label/);
});
