const { test } = require('node:test');
const assert = require('node:assert/strict');
const { spawnSync } = require('node:child_process');
const { mkdtempSync, rmSync, writeFileSync } = require('node:fs');
const path = require('node:path');
const { tmpdir } = require('node:os');
const { createRequire } = require('node:module');
const renderer = path.resolve(__dirname, '../../src/app/renderer');
const appRequire = createRequire(path.join(renderer, '../package.json'));

// New run: goal first, crew cards, per-agent models, a folder chosen through the dialog, and a footer that says where data goes.
test('Electron new run starts a mixed cloud and local crew without typing a model or a path', () => {
  const folder = mkdtempSync(path.join(tmpdir(), 'rolecrew-new-run-'));
  try {
    appRequire('esbuild').buildSync({ stdin: { contents: `
      import React from 'react';
      import {createRoot} from 'react-dom/client';
      import {NewRun} from './newrun/NewRun.jsx';
      import {recordCheck} from './connection-checks.mjs';
      import '../design/styles.css';
      import './workbench.css';
      const mixed = 'name: mixed\\nmode: delegation\\nmaxTokens: 20000\\nmain: { agent: lead, runtime: model, connection: anthropic, model: claude-opus, access: write }\\nsubagents:\\n  - { agent: researcher, runtime: ollama, model: qwen3, access: read }\\n';
      const unready = 'name: unready\\nmode: huddle\\nmain: { agent: lead, runtime: model, connection: openai, model: gpt-x, access: write }\\nsubagents:\\n  - { agent: skeptic, runtime: ollama, model: qwen3, access: read }\\n';
      const codexed = 'name: codexed\\nmode: delegation\\nmain: { agent: lead, runtime: ollama, model: qwen3, access: write }\\nsubagents:\\n  - { agent: coder, runtime: codex, access: read }\\n';
      const files = {mixed, unready, codexed};
      const models = [
        {connectionId:'anthropic',modelId:'claude-opus',name:'Claude Opus',provider:'Anthropic',location:'cloud',inputPerMillion:'15',outputPerMillion:'75',enabled:true},
        {connectionId:'ollama',modelId:'qwen3',name:'qwen3',provider:'Ollama',location:'local',inputPerMillion:null,outputPerMillion:null,enabled:true},
        {connectionId:'openai',modelId:'gpt-x',name:'GPT X',provider:'OpenAI',location:'cloud',inputPerMillion:'2',outputPerMillion:'8',enabled:true}];
      let loaded = false;
      window.finishProbe = () => { loaded = true; recordCheck('ollama', {reachable:true}); };
      window.log = [];
      window.rolecrewFolders = { choose: async () => 'C:\\\\Work\\\\ledger' };
      const client = { async request(method, params) {
        if (method === 'crews.catalog') return {crewIds:['mixed','unready','codexed'],agentIds:[],agentModels:[]};
        if (method === 'crews.get') return {crewId:params.crewId, yaml:files[params.crewId]};
        if (method === 'models.list') return {models:loaded ? models : []};
        if (method === 'connections.list') return {connections:[{connectionId:'ollama',credentialStored:false},{connectionId:'anthropic',credentialStored:true}]};
        if (method === 'workspaces.open') {
          if (params.path.endsWith('Slow') && !window.slowOnce) { window.slowOnce = true; throw new Error('RPC request timed out.'); }
          const nested = params.path.endsWith('Birthday') ? params.path + '\\\\site' : null;
          return {workspaceId:'ws-'+params.path.length, path:params.path, branch:nested ? null : 'main', files:[], isRepository:!nested, nestedRepository:nested};
        }
        if (method === 'runs.start') { if (window.failNext) { window.failNext = false; throw new Error('Choose a folder that is a git repository.'); } window.log.push(params); return {runId:'r1'}; }
        throw new Error('Unexpected ' + method);
      } };
      const root = createRoot(document.getElementById('root'));
      window.openDraft = seed => root.render(<NewRun seed={seed} client={client} connected={true} onCreated={run => window.log.push('created ' + run.runId)} openModels={() => window.log.push('models')} openCrew={id => window.log.push('crew ' + id)} />);
      window.openDraft({});
    `, loader:'jsx', resolveDir:renderer }, bundle:true, outfile:path.join(folder,'fixture.js'), loader:{'.woff2':'file','.svg':'file','.png':'file','.ico':'file'} });
    writeFileSync(path.join(folder,'index.html'), '<link href="fixture.css" rel="stylesheet"><div id="root"></div><script src="fixture.js"></script>');
    const shots = path.resolve(__dirname, '../../artifacts/ui-screens/new-run');
    const run = spawnSync(appRequire('electron'), [path.join(__dirname,'new-run-main.cjs'), '--user-data-dir='+folder, path.join(folder,'index.html'), shots], { encoding:'utf8', timeout:60000, windowsHide:true });
    if (run.error) throw run.error;
    assert.equal(run.status,0,run.stderr + run.stdout);
    assert.match(run.stdout,/New run verified/);
  } finally { rmSync(folder, { recursive:true,force:true,maxRetries:10,retryDelay:150 }); }
});
