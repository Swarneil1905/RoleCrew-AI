import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import { test } from 'node:test';

const require = createRequire(import.meta.url);
const { decode, encode, compare, sideBySide } = require('../desktop/pixel-diff.cjs');
const { screens } = require('../desktop/v03-screens.cjs');
const targets = new URL('../../docs/design/mockups/v0.3/', import.meta.url);

// A 120 x 80 dark screen with a light rule across it at row 40.
function screen(paint = () => {}) {
  const width = 120, height = 80, data = new Uint8Array(width * height * 4);
  for (let p = 0; p < width * height; p++) data.set([17, 18, 20, 255], p * 4);
  const set = (x, y, rgb) => data.set([...rgb, 255], (y * width + x) * 4);
  for (let x = 10; x < 110; x++) set(x, 40, [42, 46, 53]);
  paint(set);
  return { width, height, data };
}

test('PNG round trip keeps every pixel', () => {
  const image = screen(set => set(3, 4, [255, 0, 128]));
  const back = decode(encode(image));
  assert.equal(back.width, 120);
  assert.equal(back.height, 80);
  assert.deepEqual(back.data, image.data);
});

test('decodes rows that use every PNG filter: none, sub, up, average and Paeth', async () => {
  const image = decode(await readFile(new URL('fixtures/png-filters.png', import.meta.url)));
  assert.equal(image.width, 5);
  for (let y = 0; y < 5; y++) for (let x = 0; x < 5; x++) {
    const i = (y * 5 + x) * 4;
    assert.deepEqual([...image.data.subarray(i, i + 4)], [(x * 40 + y * 7) % 256, (x * 3 + y * 50) % 256, (200 - x * 10 - y * 20 + 256) % 256, 255], `pixel ${x},${y}`);
  }
});

test('identical screens pass', () => {
  const result = compare(screen(), screen());
  assert.equal(result.pass, true);
  assert.equal(result.changed, 0);
});

test('a rule moved down by one pixel fails', () => {
  const moved = screen(set => { for (let x = 10; x < 110; x++) { set(x, 40, [17, 18, 20]); set(x, 41, [42, 46, 53]); } });
  const result = compare(moved, screen(), { tolerance: 8, maxRatio: 1 });
  assert.equal(result.pass, false);
  assert.match(result.reason, /area/);
});

test('scattered single-pixel noise passes', () => {
  const noisy = screen(set => { for (let i = 0; i < 40; i++) set((i * 37) % 120, (i * 11) % 80 === 40 ? 2 : (i * 11) % 80, [60, 60, 60]); });
  const result = compare(noisy, screen());
  assert.ok(result.changed > 0);
  assert.equal(result.pass, true, result.reason);
});

test('an 8 x 8 change passes the area rule and a 9 x 9 change fails it', () => {
  const square = size => screen(set => { for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) set(60 + x, 10 + y, [236, 238, 241]); });
  assert.equal(compare(square(8), screen(), { maxRatio: 1 }).pass, true);
  const nine = compare(square(9), screen(), { maxRatio: 1 });
  assert.equal(nine.pass, false);
  assert.deepEqual(nine.largest, { x: 60, y: 10, w: 9, h: 9 });
});

test('too many changed pixels fail even when they are scattered', () => {
  const noisy = screen(set => { for (let y = 0; y < 80; y += 4) for (let x = 0; x < 120; x += 4) set(x, y, [200, 200, 200]); });
  const result = compare(noisy, screen());
  assert.equal(result.pass, false);
  assert.match(result.reason, /% of pixels differ/);
});

test('screens of different sizes fail', () => {
  const small = { width: 10, height: 10, data: new Uint8Array(400) };
  assert.equal(compare(small, screen()).pass, false);
});

test('sign-off pairs preserve every app pixel on the left and target pixel on the right', () => {
  const app = screen(set => set(0, 0, [255, 0, 0]));
  const target = screen(set => set(119, 79, [0, 0, 255]));
  const pair = decode(encode(sideBySide(app, target)));
  assert.deepEqual([pair.width, pair.height], [240, 80]);
  const stride = app.width * 4;
  for (let y = 0; y < app.height; y++) {
    for (const [i, image] of [app, target].entries()) {
      const offset = (y * 2 + i) * stride;
      assert.deepEqual([...pair.data.subarray(offset, offset + stride)], [...image.data.subarray(y * stride, (y + 1) * stride)]);
    }
  }
  assert.throws(() => sideBySide(app, { ...target, height: 79 }), /size/);
});

test('CI gates the component board and all eight full screens', async () => {
  const { screens: entries } = JSON.parse(await readFile(new URL('screens.json', targets), 'utf8'));
  const full = entries.filter(entry => !entry.target);
  assert.deepEqual(full.map(entry => entry.name), ['00-components', '01-run', '02-home', '03-new-run', '04-review',
    '05-crews', '06-models', '07-settings', '08-native']);
  for (const entry of full) {
    assert.equal(entry.done, true, entry.name);
    assert.equal(entry.regions, undefined, entry.name);
    assert.equal(typeof screens[entry.name]?.open, 'function', entry.name);
  }
});

test('every v0.3 target has a 1440 x 900 PNG and an offline HTML page', async () => {
  const manifest = JSON.parse(await readFile(new URL('screens.json', targets), 'utf8'));
  for (const { name, target = name, regions, done } of manifest.screens) {
    for (const [x, y, w, h] of regions ?? []) assert.ok(x >= 0 && y >= 0 && x + w <= 1440 && y + h <= 900, `${name} region fits the screen`);
    const png = decode(await readFile(new URL(target + '.png', targets)));
    assert.equal(png.width, 1440, name);
    assert.equal(png.height, 900, name);
    const html = await readFile(new URL(target + '.html', targets), 'utf8');
    assert.doesNotMatch(html, /https?:\/\//, `${name}.html loads nothing from the network`);
    assert.match(html, /src\/app\/design\/fonts\/inter-latin-wght-normal\.woff2/, `${name}.html uses the bundled Inter`);
    if (done) assert.ok(screens[name], `${name} is marked done, so tests/desktop/v03-screens.cjs must say how to open it`);
  }
});
