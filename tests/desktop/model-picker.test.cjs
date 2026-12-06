const { test } = require('node:test');
const assert = require('node:assert/strict');
const { spawnSync } = require('node:child_process');
const { mkdtempSync, rmSync, writeFileSync } = require('node:fs');
const path = require('node:path');
const { tmpdir } = require('node:os');
const { createRequire } = require('node:module');
const renderer = path.resolve(__dirname, '../../src/app/renderer');
const appRequire = createRequire(path.join(renderer, '../package.json'));

// The picker runs in a real window with 500 OpenRouter-sized models and is driven with real key events.
test('Electron ModelPicker: keyboard, filtering, Set up rows and 500 models', () => {
  const folder = mkdtempSync(path.join(tmpdir(), 'rolecrew-picker-'));
  try {
    appRequire('esbuild').buildSync({ stdin: { contents: `
      import React, {useState} from 'react';
      import {createRoot} from 'react-dom/client';
      import {ModelPicker} from '../design/ModelPicker.jsx';
      import '../design/styles.css';
      import './workbench.css';
      const m = (connectionId, modelId, over) => ({modelId,name:modelId,connectionId,provider:connectionId,location:'cloud',contextWindow:128000,supportsTools:true,
        supportsVision:false,inputPerMillion:'0.15',outputPerMillion:'0.60',priceSource:'bundled',priceAsOf:'2026-11-01',enabled:true,...over});
      const models = [m('ollama','llama3.2:3b',{location:'local',inputPerMillion:'0',outputPerMillion:'0',priceSource:'local',supportsTools:false}),
        m('openai','gpt-4o-mini'), m('openai','gpt-5-preview',{inputPerMillion:null,outputPerMillion:null,priceSource:'unknown',supportsVision:true}),
        ...Array.from({length:500},(_,i)=>m('openrouter','anthropic/model-'+i,{name:'anthropic/model-'+i}))];
      const providers = [{id:'ollama',name:'Ollama',configured:true},{id:'openai',name:'OpenAI',configured:true},{id:'openrouter',name:'OpenRouter',configured:true},
        {id:'anthropic',name:'Anthropic',configured:false},{id:'kimi',name:'Kimi',configured:false}];
      window.events = [];
      function App() { const [value, setValue] = useState(null);
        return <div style={{padding:24}}><ModelPicker models={models} providers={providers} value={value} label="Main agent model"
          onChange={model => { window.events.push('chose ' + model.modelId); setValue({connectionId:model.connectionId,modelId:model.modelId}); }}
          onSetUp={id => window.events.push('setup ' + id)} /></div>; }
      createRoot(document.getElementById('root')).render(<App/>);
    `, loader:'jsx', resolveDir:renderer }, bundle:true, outfile:path.join(folder,'fixture.js'), loader:{'.woff2':'file','.svg':'file','.png':'file','.ico':'file'} });
    writeFileSync(path.join(folder,'index.html'), '<link href="fixture.css" rel="stylesheet"><div id="root"></div><script src="fixture.js"></script>');
    const shots = path.resolve(__dirname, '../../artifacts/ui-screens/model-picker');
    const run = spawnSync(appRequire('electron'), [path.join(__dirname,'model-picker-main.cjs'), '--user-data-dir='+folder, path.join(folder,'index.html'), shots], { encoding:'utf8', timeout:60000 });
    if (run.error) throw run.error;
    assert.equal(run.status,0,run.stderr + run.stdout);
    assert.match(run.stdout,/Model picker verified/);
  } finally { rmSync(folder, { recursive:true,force:true,maxRetries:10,retryDelay:150 }); }
});
