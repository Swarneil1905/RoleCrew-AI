const { test } = require('node:test');
const assert = require('node:assert/strict');
const { spawnSync } = require('node:child_process');
const { mkdtempSync, rmSync, writeFileSync } = require('node:fs');
const path = require('node:path');
const { tmpdir } = require('node:os');
const { createRequire } = require('node:module');
const renderer = path.resolve(__dirname, '../../src/app/renderer');
const appRequire = createRequire(path.join(renderer, '../package.json'));

// The owner's composer and the reconciliation banner, in a hidden window with a recording client.
test('the composer sends to a chosen agent and the banner reconciles an interrupted step', () => {
  const folder = mkdtempSync(path.join(tmpdir(), 'rolecrew-composer-'));
  try {
    appRequire('esbuild').buildSync({ stdin: { contents: `
      import React from 'react';
      import {createRoot} from 'react-dom/client';
      import {Composer} from './Composer.jsx';
      import {ReconcileBanner} from './ReconcileBanner.jsx';
      import '../design/styles.css';
      import './workbench.css';
      const agents = [{agentId:'analyst',name:'Analyst',writes:true},{agentId:'reviewer',name:'Reviewer',writes:false}];
      window.log = [];
      const client = { async request(method, params) { window.log.push({method, params}); return {messageId:'m1'}; } };
      const live = {runId:'r1', state:'running', agents};
      const stuck = {runId:'r2', state:'needs_reconciliation', agents};
      const done = {runId:'r3', state:'completed', agents, goal:'Summarize returns'};
      window.opened = [];
      function Ending() {
        const [state, setState] = React.useState('running');
        window.endRun = () => setState('completed');
        return <Composer run={{runId:'r4', state, agents, goal:'Summarize returns'}} client={client} />;
      }
      createRoot(document.getElementById('root')).render(<main style={{padding:16,display:'grid',gap:16,maxWidth:760}}>
        <section id="live"><Composer run={live} client={client} refresh={async () => {}} /></section>
        <section id="stuck"><ReconcileBanner run={stuck} client={client} refresh={async () => {}} navigate={a => window.opened.push(a.tab)} /></section>
        <section id="ending"><Ending /></section>
        <section id="done"><Composer run={done} client={client} onNewRun={seed => { window.seed = seed; }} /></section></main>);
    `, loader:'jsx', resolveDir:renderer }, bundle:true, outfile:path.join(folder,'fixture.js'), loader:{'.woff2':'file','.svg':'file','.png':'file','.ico':'file'} });
    writeFileSync(path.join(folder,'index.html'), '<link href="fixture.css" rel="stylesheet"><div id="root"></div><script src="fixture.js"></script>');
    const shots = path.resolve(__dirname, '../../artifacts/ui-screens/composer');
    const run = spawnSync(appRequire('electron'), [path.join(__dirname,'composer-main.cjs'), '--user-data-dir='+folder, path.join(folder,'index.html'), shots], { encoding:'utf8', timeout:60000 });
    if (run.error) throw run.error;
    assert.equal(run.status,0,run.stderr + run.stdout);
    assert.match(run.stdout,/Composer verified/);
  } finally { rmSync(folder, { recursive:true,force:true,maxRetries:10,retryDelay:150 }); }
});
