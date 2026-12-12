const { test } = require('node:test');
const assert = require('node:assert/strict');
const { spawnSync } = require('node:child_process');
const { mkdtempSync, rmSync, writeFileSync } = require('node:fs');
const path = require('node:path');
const { tmpdir } = require('node:os');
const { createRequire } = require('node:module');
const renderer = path.resolve(__dirname, '../../src/app/renderer');
const appRequire = createRequire(path.join(renderer, '../package.json'));

// The Models screen runs against recorded responses. The stand-in client keeps the secret on its own side, like the core.
test('Electron Models screen: add, test, replace and remove a key; unreachable, key rejected and empty states', () => {
  const folder = mkdtempSync(path.join(tmpdir(), 'rolecrew-models-'));
  try {
    appRequire('esbuild').buildSync({ stdin: { contents: `
      import React from 'react';
      import {createRoot} from 'react-dom/client';
      import {Models} from './models/Models.jsx';
      import '../design/styles.css';
      import './workbench.css';
      const ollama = {connectionId:'ollama',provider:'ollama',endpoint:'http://localhost:11434',credentialStored:false,credentialChangedAt:null};
      const model = (id, over) => ({modelId:id,name:id,connectionId:'openai',provider:'openai',location:'cloud',contextWindow:128000,supportsTools:true,
        supportsVision:false,inputPerMillion:'0.15',outputPerMillion:'0.60',priceSource:'bundled',priceAsOf:'2026-11-01',enabled:true,...over});
      const state = window.fixture = { connections:[ollama], models:[], log:[], secret:null, hold:null, acceptKey:false };
      if (location.search === '?hold') state.hold = new Promise(resolve => { window.release = resolve; });
      const listeners = new Set();
      window.rolecrew = { subscribe(listener) { listeners.add(listener); return () => listeners.delete(listener); } };
      window.emit = (...events) => listeners.forEach(listener => listener({ params: { runId: 'profile',
        events: events.map(([type, payload]) => ({ type, at: new Date().toISOString(), payload: { connectionId: 'ollama', ...payload } })) } }));
      const cli = (name, status, detail) => ({ name, available: status !== 'missing', detail, status, fix: '' });
      state.checks = [cli('Git', 'found', 'git version 2.47.1'), cli('Claude Code', 'found', '2.1.0 (Claude Code)'), cli('Codex', 'missing', 'Not found on PATH'), cli('Gemini CLI', 'needs_sign_in', '0.9.0')];
      state.copied = null;
      navigator.clipboard.writeText = async text => { state.copied = text; };
      state.ollama = { running: false, version: null, endpoint: 'http://localhost:11434', message: 'Ollama is not running at http://localhost:11434. Start Ollama, then retry.', models: [] };
      const installed = (model, over) => ({ model, family: 'llama', parameterSize: '3.2B', quantization: 'Q4_K_M', sizeBytes: 2019393189, modifiedAt: '2026-12-01T10:00:00Z', ...over });
      window.installed = installed;
      const client = { async request(method, params) {
        state.log.push({method, params:JSON.parse(JSON.stringify(params))});
        if (state.hold && method === 'connections.list') await state.hold;
        const find = id => state.connections.find(c => c.connectionId === id);
        switch (method) {
          case 'connections.list': return {connections:JSON.parse(JSON.stringify(state.connections))};
          case 'models.list': return {models:JSON.parse(JSON.stringify(state.models))};
          case 'connections.add': state.connections.push({connectionId:params.provider,provider:params.provider,endpoint:params.endpoint,credentialStored:false,credentialChangedAt:null}); return {};
          case 'connections.setKey': state.secret = params.key; Object.assign(find(params.connectionId), {credentialStored:true,credentialChangedAt:'2026-12-05T09:30:00Z'}); return {};
          case 'connections.remove': state.connections = state.connections.filter(c => c.connectionId !== params.connectionId); state.models = state.models.filter(m => m.connectionId !== params.connectionId); state.secret = null; return {};
          case 'crews.catalog': return {agentIds:['a'],agentModels:[{agentId:'a',model:null}],crewIds:['returns-review']};
          case 'crews.list': return {crews:[{crewId:'returns-review',yaml:'name: returns-review\\nmode: huddle\\nmain: { agent: a, runtime: model, connection: openai }\\nsubagents: []'}]};
          case 'connections.test':
            if (state.testHold) await state.testHold;
            if (params.connectionId === 'ollama') return {connectionId:'ollama',reachable:false,modelCount:0,code:'provider.unreachable',message:'Ollama is not running at http://localhost:11434. Start Ollama, then test again.'};
            if (!state.acceptKey) return {reachable:false,modelCount:0,code:'provider.auth',message:'OpenAI rejected the key. Replace it in Models.'};
            state.models = [model('gpt-4o-mini'), model('gpt-5-preview',{inputPerMillion:null,outputPerMillion:null,priceSource:'unknown',priceAsOf:null,supportsVision:true})];
            return {reachable:true,modelCount:2,message:'OpenAI is reachable with 2 models.'};
          case 'models.setEnabled': state.models.forEach(m => { if (m.modelId === params.modelId) m.enabled = params.enabled; }); return {};
          case 'prices.set': state.models.forEach(m => { if (m.modelId === params.modelId) Object.assign(m, {inputPerMillion:params.inputPerMillion,outputPerMillion:params.outputPerMillion,priceSource:'user'}); }); return {};
          case 'system.checks': if (state.holdLive) await state.holdLive; return {checks:JSON.parse(JSON.stringify(state.checks)),checkedAt:new Date().toISOString()};
          case 'system.lastChecks': return state.lastChecks ? JSON.parse(JSON.stringify(state.lastChecks)) : {checks:[]};
          case 'ollama.list': if (state.holdLive) await state.holdLive; return {...JSON.parse(JSON.stringify(state.ollama)),checkedAt:new Date().toISOString()};
          case 'ollama.last': return state.lastOllama ? JSON.parse(JSON.stringify(state.lastOllama)) : {running:false,version:null,endpoint:'',message:'',models:[]};
          case 'events.subscribe': return { subscriptionId: 'profile-sub' };
          case 'events.unsubscribe': return {};
          case 'ollama.pull': return new Promise((resolve, reject) => { state.pulling = { resolve, reject, model: params.model }; });
          case 'ollama.cancelPull': window.emit(['model.pull_failed', { modelId: params.model, code: 'pull.cancelled', message: 'Download cancelled.' }]); state.pulling.reject(new Error('cancelled')); return {};
          case 'ollama.remove': state.ollama.models = state.ollama.models.filter(m => m.model !== params.model); return {};
          default: throw new Error('Unexpected ' + method);
        } } };
      createRoot(document.getElementById('root')).render(<Models client={client} connected={true}/>);
    `, loader:'jsx', resolveDir:renderer }, bundle:true, outfile:path.join(folder,'fixture.js'), loader:{'.woff2':'file','.svg':'file','.png':'file','.ico':'file'} });
    writeFileSync(path.join(folder,'index.html'), '<link href="fixture.css" rel="stylesheet"><div id="root"></div><script src="fixture.js"></script>');
    const shots = path.resolve(__dirname, '../../artifacts/ui-screens/models');
    const run = spawnSync(appRequire('electron'), [path.join(__dirname,'models-main.cjs'), '--user-data-dir='+folder, path.join(folder,'index.html'), shots], { encoding:'utf8', timeout:60000 });
    if (run.error) throw run.error;
    assert.equal(run.status,0,run.stderr + run.stdout);
    assert.match(run.stdout,/Models screen verified/);
  } finally { rmSync(folder, { recursive:true,force:true,maxRetries:10,retryDelay:150 }); }
});
