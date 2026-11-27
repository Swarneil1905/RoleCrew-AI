import { readFile, writeFile } from 'node:fs/promises';

export function renderTokens(tokens) {
  const declarations = values => Object.entries(values)
    .map(([name, value]) => `  --${name.replaceAll('.', '-')}: ${value};`).join('\n');
  const systemLight = `@media (prefers-color-scheme: light) {\n:root:not([data-theme]), :root[data-theme="system"] {\n  color-scheme: light;\n${declarations(tokens.themes.light)}\n}\n}\n`;
  return `/* Generated from tokens.json. Run npm run tokens; do not edit. */\n:root {\n${declarations(tokens.shared)}\n}\n\n` +
    Object.entries(tokens.themes).map(([name, values]) =>
      `${name === 'dark' ? ':root, ' : ''}[data-theme="${name}"] {\n  color-scheme: ${name};\n${declarations(values)}\n}`).join('\n\n') + '\n\n' + systemLight;
}

const source = new URL('../design/tokens.json', import.meta.url);
const output = new URL('../design/tokens.css', import.meta.url);
const css = renderTokens(JSON.parse(await readFile(source, 'utf8')));
if (process.argv.includes('--check')) {
  if (await readFile(output, 'utf8') !== css) throw new Error('tokens.css is stale; run npm run tokens');
} else {
  await writeFile(output, css);
}
