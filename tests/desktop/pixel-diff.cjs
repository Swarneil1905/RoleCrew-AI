// Pixel gate for the v0.3 target screens (RD-01). No dependencies: PNG in and out through zlib.
// A screen passes when few pixels differ AND no group of changed pixels is bigger than a small block.
// Anti-aliasing noise is scattered single pixels; a moved edge, a new word or a wrong color is a group.
const zlib = require('node:zlib');

const DEFAULTS = Object.freeze({ tolerance: 16, maxRatio: 0.005, maxBlob: 8 });
const SIGNATURE = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);

const CRC = new Int32Array(256).map((_, n) => {
  let c = n;
  for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
  return c;
});
function crc32(bytes) {
  let c = -1;
  for (const byte of bytes) c = CRC[(c ^ byte) & 0xff] ^ (c >>> 8);
  return (c ^ -1) >>> 0;
}

/** Decodes an 8-bit, non-interlaced RGB or RGBA PNG into { width, height, data: RGBA bytes }. */
function decode(buffer) {
  if (!buffer.subarray(0, 8).equals(SIGNATURE)) throw new Error('not a PNG');
  let offset = 8, width = 0, height = 0, channels = 0;
  const idat = [];
  while (offset < buffer.length) {
    const length = buffer.readUInt32BE(offset);
    const type = buffer.toString('latin1', offset + 4, offset + 8);
    const body = buffer.subarray(offset + 8, offset + 8 + length);
    if (type === 'IHDR') {
      width = body.readUInt32BE(0); height = body.readUInt32BE(4);
      const [depth, color, , , interlace] = body.subarray(8, 13);
      if (depth !== 8 || interlace !== 0 || (color !== 2 && color !== 6)) throw new Error('only 8-bit RGB or RGBA, not interlaced');
      channels = color === 6 ? 4 : 3;
    } else if (type === 'IDAT') idat.push(body);
    else if (type === 'IEND') break;
    offset += 12 + length;
  }
  const raw = zlib.inflateSync(Buffer.concat(idat));
  const stride = width * channels;
  const rows = Buffer.alloc(stride * height);
  for (let y = 0; y < height; y++) {
    const filter = raw[y * (stride + 1)];
    const line = raw.subarray(y * (stride + 1) + 1, (y + 1) * (stride + 1));
    const out = rows.subarray(y * stride, (y + 1) * stride);
    const up = y ? rows.subarray((y - 1) * stride, y * stride) : null;
    for (let i = 0; i < stride; i++) {
      const a = i >= channels ? out[i - channels] : 0;
      const b = up ? up[i] : 0;
      const c = up && i >= channels ? up[i - channels] : 0;
      let value = line[i];
      if (filter === 1) value += a;
      else if (filter === 2) value += b;
      else if (filter === 3) value += (a + b) >> 1;
      else if (filter === 4) {
        const p = a + b - c, pa = Math.abs(p - a), pb = Math.abs(p - b), pc = Math.abs(p - c);
        value += pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
      } else if (filter !== 0) throw new Error('bad PNG filter ' + filter);
      out[i] = value & 0xff;
    }
  }
  if (channels === 4) return { width, height, data: new Uint8Array(rows) };
  const data = new Uint8Array(width * height * 4);
  for (let p = 0; p < width * height; p++) {
    data.set(rows.subarray(p * 3, p * 3 + 3), p * 4);
    data[p * 4 + 3] = 255;
  }
  return { width, height, data };
}

/** Encodes RGBA bytes as a PNG. */
function encode({ width, height, data }) {
  const raw = Buffer.alloc((width * 4 + 1) * height);
  for (let y = 0; y < height; y++) Buffer.from(data.buffer, data.byteOffset + y * width * 4, width * 4).copy(raw, y * (width * 4 + 1) + 1);
  const chunk = (type, body) => {
    const head = Buffer.alloc(8);
    head.writeUInt32BE(body.length, 0);
    head.write(type, 4, 'latin1');
    const tail = Buffer.alloc(4);
    tail.writeUInt32BE(crc32(Buffer.concat([head.subarray(4), body])), 0);
    return Buffer.concat([head, body, tail]);
  };
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(width, 0); ihdr.writeUInt32BE(height, 4);
  ihdr.set([8, 6, 0, 0, 0], 8);
  return Buffer.concat([SIGNATURE, chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}

/**
 * Compares two decoded images. Returns { pass, reason, changed, ratio, largest, mask }.
 * changed: pixels whose largest channel difference is over `tolerance`.
 * largest: bounding box of the biggest 8-connected group of changed pixels.
 */
function compare(app, target, options = {}) {
  const { tolerance, maxRatio, maxBlob } = { ...DEFAULTS, ...options };
  if (app.width !== target.width || app.height !== target.height)
    return { pass: false, reason: `size ${app.width}x${app.height} is not ${target.width}x${target.height}`, changed: 0, ratio: 1, largest: null, mask: null };
  const { width, height } = app;
  const mask = new Uint8Array(width * height);
  let changed = 0;
  for (let p = 0; p < mask.length; p++) {
    const i = p * 4;
    const delta = Math.max(Math.abs(app.data[i] - target.data[i]), Math.abs(app.data[i + 1] - target.data[i + 1]),
      Math.abs(app.data[i + 2] - target.data[i + 2]), Math.abs(app.data[i + 3] - target.data[i + 3]));
    if (delta > tolerance) { mask[p] = 1; changed++; }
  }
  let largest = null;
  const seen = new Uint8Array(mask.length);
  const queue = new Int32Array(mask.length);
  for (let start = 0; start < mask.length; start++) {
    if (!mask[start] || seen[start]) continue;
    let head = 0, tail = 0, x0 = width, y0 = height, x1 = -1, y1 = -1;
    queue[tail++] = start; seen[start] = 1;
    while (head < tail) {
      const p = queue[head++], x = p % width, y = (p - x) / width;
      if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
      for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) {
        const nx = x + dx, ny = y + dy;
        if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
        const n = ny * width + nx;
        if (mask[n] && !seen[n]) { seen[n] = 1; queue[tail++] = n; }
      }
    }
    const box = { x: x0, y: y0, w: x1 - x0 + 1, h: y1 - y0 + 1 };
    if (!largest || Math.max(box.w, box.h) > Math.max(largest.w, largest.h)) largest = box;
  }
  const ratio = changed / mask.length;
  const blob = largest && (largest.w > maxBlob || largest.h > maxBlob);
  const reason = ratio > maxRatio ? `${(ratio * 100).toFixed(2)}% of pixels differ (limit ${(maxRatio * 100).toFixed(2)}%)`
    : blob ? `a ${largest.w} x ${largest.h} px area at ${largest.x},${largest.y} differs (limit ${maxBlob} x ${maxBlob})` : '';
  return { pass: !reason, reason, changed, ratio, largest, mask };
}

/** The target dimmed, with every changed pixel in red, for a person to read. */
function diffImage(target, mask) {
  const data = new Uint8Array(target.data.length);
  for (let p = 0; p < mask.length; p++) {
    const i = p * 4;
    const grey = Math.round((target.data[i] + target.data[i + 1] + target.data[i + 2]) / 9);
    data.set(mask[p] ? [255, 48, 48, 255] : [grey, grey, grey, 255], i);
  }
  return { width: target.width, height: target.height, data };
}

/** Preserve full resolution and row order for the PR and CI artifact. */
function sideBySide(app, target) {
  if (app.width !== target.width || app.height !== target.height) throw new Error('Expected images of equal size');
  const stride = app.width * 4;
  const data = new Uint8Array(stride * 2 * app.height);
  for (let y = 0; y < app.height; y++) {
    const start = y * stride;
    data.set(app.data.subarray(start, start + stride), start * 2);
    data.set(target.data.subarray(start, start + stride), start * 2 + stride);
  }
  return { width: app.width * 2, height: app.height, data };
}

module.exports = { DEFAULTS, decode, encode, compare, diffImage, sideBySide };
