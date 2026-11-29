'use strict';
const fs = require('node:fs/promises');
const path = require('node:path');
const { tmpdir } = require('node:os');

async function remove() {
  const profile = path.resolve(process.argv[2]);
  const parent = await fs.realpath(path.dirname(profile));
  if (parent !== await fs.realpath(tmpdir()) || !/^rolecrew-ui-fixture-[a-zA-Z0-9]+$/.test(path.basename(profile)))
    throw new Error('Expected a generated temporary fixture profile.');
  const entry = await fs.lstat(profile);
  if (!entry.isDirectory() || entry.isSymbolicLink()) throw new Error('Expected a fixture directory.');
  await fs.rm(profile, {recursive:true,force:true,maxRetries:20,retryDelay:100});
}

process.stdin.once('end', () => remove().catch(() => { process.exitCode = 1; }));
process.stdin.resume();
