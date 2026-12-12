const { test } = require('node:test');
const assert = require('node:assert/strict');
const { spawnSync } = require('node:child_process');
const { mkdtempSync, rmSync, writeFileSync } = require('node:fs');
const path = require('node:path');
const { tmpdir } = require('node:os');
const { createRequire } = require('node:module');
const renderer = path.resolve(__dirname, '../../src/app/renderer');
const appRequire = createRequire(path.join(renderer, '../package.json'));

// First launch: the layout chooser, then Home with setup checks, recent runs and crew templates.
test('Electron first launch chooser stores the layout, and Home lists setup, recent runs and crew templates', () => {
  const folder = mkdtempSync(path.join(tmpdir(), 'rolecrew-home-'));
  try {
    appRequire('esbuild').buildSync({ stdin: { contents: `
      import React from 'react';
      import {createRoot} from 'react-dom/client';
      import {FirstLaunch} from './home/FirstLaunch.jsx';
      import {Home} from './home/Home.jsx';
      import '../design/styles.css';
      import './workbench.css';
      history.replaceState(null, '', '?firstLaunch=1');
      const checks = [{name:'Git',available:true,detail:'git version 2.47.1',status:'found',fix:''},
        {name:'Codex',available:false,detail:'Not found on PATH',status:'missing',fix:'Install Codex, then recheck.'}];
      const runs = [{runId:'a',crewId:'crew:bug-fix',goal:'Older run',state:'completed',lastSeq:1,updatedAt:'2026-12-04T10:00:00Z'},
        {runId:'b',crewId:'crew:bug-fix',goal:'Newest run',state:'running',lastSeq:1,updatedAt:'2026-12-05T10:00:00Z'}];
      window.log = [];
      const client = { async request(method, params) {
        if (method === 'system.checks') return {checks};
        if (method === 'crews.get') return {crewId:params.crewId,yaml:'name: x\\ndescription: Checked against the crew file.\\nmode: huddle\\nmain: { agent: a }\\nsubagents: [{ agent: b }]'};
        if (method === 'crews.catalog') return {crewIds:['bug-fix','analyst-debate'],agentIds:[],agentModels:[]};
        throw new Error('Unexpected ' + method);
      } };
      createRoot(document.getElementById('root')).render(<FirstLaunch><Home client={client} connected={true} runs={runs}
        openRun={run => window.log.push('open ' + run.runId)} onNewRun={crew => window.log.push('new ' + (crew || ''))} openModels={() => window.log.push('models')} /></FirstLaunch>);
    `, loader:'jsx', resolveDir:renderer }, bundle:true, outfile:path.join(folder,'fixture.js'), loader:{'.woff2':'file','.svg':'file','.png':'file','.ico':'file'} });
    writeFileSync(path.join(folder,'index.html'), '<link href="fixture.css" rel="stylesheet"><div id="root"></div><script src="fixture.js"></script>');
    const shots = path.resolve(__dirname, '../../artifacts/ui-screens/home');
    const run = spawnSync(appRequire('electron'), [path.join(__dirname,'home-main.cjs'), '--user-data-dir='+folder, path.join(folder,'index.html'), shots], { encoding:'utf8', timeout:60000 });
    if (run.error) throw run.error;
    assert.equal(run.status,0,run.stderr + run.stdout);
    assert.match(run.stdout,/Home verified/);
  } finally { rmSync(folder, { recursive:true,force:true,maxRetries:10,retryDelay:150 }); }
});
