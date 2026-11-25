import { test } from "node:test";
import assert from "node:assert/strict";
import { build } from "esbuild";
import Module from "node:module";
import { fileURLToPath } from "node:url";

test("React evidence table renders accessible search, reusable headers/cells and exact strings", async () => {
  const result = await build({ stdin: { contents: `
    import React from 'react';
    import { renderToStaticMarkup } from 'react-dom/server';
    import { EvidenceTable } from './EvidenceTable.jsx';
    export const html = renderToStaticMarkup(<EvidenceTable rows={[{cell:'Sheet1!J126',amount:'9007199254740993.12500'}]} label="West" group="Region" measure="Revenue" sheet="Sheet1" isRowChart={false}/>);
  `, loader: "jsx", resolveDir: fileURLToPath(new URL(".", import.meta.url)) }, bundle: true, write: false, platform: "node", format: "cjs", jsx: "automatic" });
  const rendered = new Module(fileURLToPath(import.meta.url));
  rendered.filename = fileURLToPath(import.meta.url);
  rendered._compile(result.outputFiles[0].text, rendered.filename);
  const html = rendered.exports.html;
  assert.match(html, /Find a source row/);
  assert.match(html, /type="search"/);
  assert.match(html, /aria-controls=/);
  assert.match(html, /role="status" aria-live="polite"/);
  assert.match(html, /<th scope="col"[^>]*>Revenue<\/th>/);
  assert.match(html, /<td>Sheet1!J126<\/td>/);
  assert.match(html, /<td>9007199254740993\.12500<\/td>/);
  assert.match(html, /<button disabled="">Clear<\/button>/);
});
