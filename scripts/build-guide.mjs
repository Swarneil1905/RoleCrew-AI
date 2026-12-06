import assert from 'node:assert/strict';
import {readFile, mkdir, copyFile} from 'node:fs/promises';
import {fileURLToPath} from 'node:url';
import path from 'node:path';

const source = fileURLToPath(new URL('../docs/guide/', import.meta.url));
const out = fileURLToPath(new URL('../artifacts/user-guide/', import.meta.url));
const html = await readFile(path.join(source,'index.html'),'utf8');
const ids = [...html.matchAll(/\bid="([^"]+)"/g)].map(m => m[1]);
assert.equal(new Set(ids).size, ids.length, 'Duplicate guide anchor');
for (const id of ['layouts','setup','concepts','crews','runtimes','security','troubleshooting']) {
  assert.ok(ids.includes(id), 'Missing guide section ' + id);
}
for (const [,id] of html.matchAll(/href="#([^"]+)"/g)) assert.ok(ids.includes(id), 'Broken guide link ' + id);
await mkdir(out,{recursive:true});
for (const file of ['index.html','style.css','chooser.png','workbench.png','native.png']) await copyFile(path.join(source,file),path.join(out,file));
console.log('Built offline guide in ' + out);
