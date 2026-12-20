// Builds the v0.3 component gallery (RD-03) into artifacts/gallery/ and returns the page path.
// The gallery lives under tests/, outside the packaged app's files, so it never ships.
// node tests/desktop/build-gallery.cjs   prints the page path to open in the app's Electron.
const fs = require('node:fs');
const path = require('node:path');
const { createRequire } = require('node:module');

const appDir = path.resolve(__dirname, '../../src/app');
const out = path.resolve(__dirname, '../../artifacts/gallery');

function buildGallery() {
  const esbuild = createRequire(path.join(appDir, 'package.json'))('esbuild');
  fs.mkdirSync(out, { recursive: true });
  esbuild.buildSync({
    entryPoints: [path.join(__dirname, 'gallery', 'gallery.jsx')], bundle: true, outfile: path.join(out, 'gallery.js'),
    loader: { '.woff2': 'file', '.svg': 'file', '.png': 'file', '.ico': 'file' }, nodePaths: [path.join(appDir, 'node_modules')],
    logLevel: 'error',
  });
  const page = path.join(out, 'gallery.html');
  fs.writeFileSync(page, `<!doctype html>
<html lang="en" data-theme="dark">
<head><meta charset="utf-8"><title>RoleCrew components</title><link rel="stylesheet" href="gallery.css"></head>
<body><div id="root"></div><script src="gallery.js"></script></body>
</html>
`);
  return page;
}

module.exports = { buildGallery };
if (require.main === module) console.log(buildGallery());
