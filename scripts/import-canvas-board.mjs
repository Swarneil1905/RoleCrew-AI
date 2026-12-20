// Turns a board saved from the v0.3 design canvas (*.dc.html) into an offline target page (RD-01).
// node scripts/import-canvas-board.mjs <board.dc.html> <name>   writes docs/design/mockups/v0.3/<name>.html
// The page uses the fonts the app bundles, so the gate compares design, not font rendering.
import { readFile, writeFile } from 'node:fs/promises';

const [source, name] = process.argv.slice(2);
if (!source || !name) throw new Error('usage: node scripts/import-canvas-board.mjs <board.dc.html> <name>');

const fonts = '../../../../src/app/design/fonts';
const faces = `@font-face{font-family:Inter;src:url(${fonts}/inter-latin-wght-normal.woff2) format('woff2');font-weight:100 900;font-style:normal}
@font-face{font-family:'JetBrains Mono';src:url(${fonts}/jetbrains-mono-latin-wght-normal.woff2) format('woff2');font-weight:100 800;font-style:normal}`;

export function importBoard(html) {
  const helmet = html.match(/<helmet>([\s\S]*?)<\/helmet>/)?.[1] ?? '';
  const styles = helmet.replace(/<link[^>]*fonts\.googleapis[^>]*>\s*/g, '').replace('<style>', `<style>\n${faces}\n`);
  const title = html.match(/<title>([^<]*)<\/title>/)?.[1] ?? name;
  const body = html.match(/<x-dc>([\s\S]*?)<\/x-dc>/)?.[1].replace(/<helmet>[\s\S]*?<\/helmet>/, '').trim();
  if (!body) throw new Error('no board body found');
  if (/https?:\/\//.test(styles + body)) throw new Error('the board loads something from the network');
  // The canvas copy of the RoleCrew logo becomes the app's own file.
  const page = body.replaceAll('/_blob/060404dd6c785b6a95ad5ce94655408c', '../../../../src/app/brand/rolecrew.png');
  if (page.includes('/_blob/')) throw new Error('the board uses a canvas asset this script does not map');
  return `<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<title>${title}: RoleCrew v0.3 target</title>
${styles.trim()}
</head>
<body>
${page}
</body>
</html>
`;
}

await writeFile(new URL(`../docs/design/mockups/v0.3/${name}.html`, import.meta.url), importBoard(await readFile(source, 'utf8')));
