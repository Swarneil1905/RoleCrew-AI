const { test } = require('node:test');
const assert = require('node:assert/strict');
const { spawnSync } = require('node:child_process');
const { mkdtempSync, rmSync, writeFileSync } = require('node:fs');
const path = require('node:path');
const { tmpdir } = require('node:os');
const { createRequire } = require('node:module');
const renderer = path.resolve(__dirname, '../../src/app/renderer');
const appRequire = createRequire(path.join(renderer, '../package.json'));

test('Electron thread scrolls 10,000 rows, filters and expands recorded calls', () => {
  const folder = mkdtempSync(path.join(tmpdir(), 'rolecrew-thread-'));
  try {
    appRequire('esbuild').buildSync({ stdin: { contents: `
      import React, {useState} from 'react';
      import {createRoot} from 'react-dom/client';
      import {ThreadLog} from './Thread.jsx';
      import {DiffReview} from './DiffReview.jsx';
      import {ThreadHistory} from './thread-model.mjs';
      import '../design/styles.css';
      const history = new ThreadHistory();
      let seq = 0;
      add('rolecrew.workspace.diff_updated',{proposalId:'t/review',state:'proposed',files:[
        {path:'reports/a.txt',added:1,removed:1,patch:'@@ -40 +80 @@\\n-old\\n+new'},
        {path:'reports/b.txt',added:2,removed:0}],added:3,removed:1});
      function add(type,payload) { history.append([{runId:'sales',seq:++seq, at:'2026-11-27T14:00:00Z', actor:{kind:'user'},type,payload}]); }
      for(let i=0;i<10000;i++) add('message.user_posted',{text:'Entry '+i,to:'all'});
      add('tool.started',{toolCallId:'read1',name:'read_file',turnId:'turn1',argsDigest:'document-input',summary:'notes/input.md'});
      window.decisions = [];
      let trace;
      const readArtifact = async () => ({content:JSON.stringify({kind:'report',summary:'Sales reviewed',findings:[],trace})});
      function App() {
        const [revision,update]=useState(0);
        window.handoff = () => {
          const fromSeq = seq + 1;
          add('rolecrew.handoff.started', {handoffId:'review',fromAgent:'Lead',toAgent:'Analyst',task:'Review sales'});
          for (let i=0;i<20;i++) add('message.user_posted',{text:'Source [REDACTED] '+i});
          trace = {runId:'sales',handoffId:'review',fromAgent:'Lead',toAgent:'Analyst',fromSeq,toSeq:seq};
          add('rolecrew.artifact.recorded',{artifactId:'report',kind:'report',blobHash:'fixture-report'});
          add('rolecrew.handoff.completed',{handoffId:'review',status:'completed',artifactId:'report'});
          update(v=>v+1);
        };
        window.appendActivity = () => {add('message.user_posted',{text:'Later entry',to:'all'});update(v=>v+1);};
        window.ownerQuestion = () => {
          add('rolecrew.approval.requested', {approvalId:'owner-question', kind:'ask_human', detail:'Which period?', files:[]});
          update(v=>v+1);
        };
        window.ask = (id, legacy = false) => {
          const previewId = id === 'b' ? id : 'packet-' + id;
          add('rolecrew.dispatch.previewed', { previewId, packet:'Analyze returns', consentScope:'scope-'+id, provider:'ollama', model:'local' });
          if (id === 'b') {
            add('rolecrew.approval.requested', { approvalId:id, previewId, agentId:'Analyst', kind:'every_step',
              detail:'Send the instruction to local', files:[], savableRuleId:'rule-b' });
            update(v=>v+1); return;
          }
          if (legacy) { update(v=>v+1); return; }
          add('rolecrew.approval.decided', { approvalId:previewId, decision:'approve' });
          add('rolecrew.approval.requested', { approvalId:id, turnId:'t', previewId, agentId:'Analyst', kind:'write',
            detail:'Write report '+id, files:['reports/output.csv'], rule:'Review file writes' });
          update(v=>v+1);
        };
        const [tab, setTab] = useState('thread');
        // The run workspace shows the Diff as a sibling sub-tab of the thread.
        return <><button id="Run-diff" onClick={()=>setTab('diff')}>Diff</button><button id="Run-thread" onClick={()=>setTab('thread')}>Thread</button>
          {tab === 'diff' ? <DiffReview proposals={history.diffs} revision={revision}/> :
          <ThreadLog history={history} revision={revision} readArtifact={readArtifact} onDecision={async params=>{
          window.decisions.push(params);
          add('rolecrew.approval.decided',params);update(v=>v+1);
        }}/>}</>;
      }
      createRoot(document.getElementById('root')).render(<App/>);
    `, loader:'jsx',resolveDir:renderer }, bundle:true, outfile:path.join(folder,'fixture.js'), loader:{'.woff2':'file','.svg':'file','.png':'file','.ico':'file'} });
    writeFileSync(path.join(folder,'index.html'), '<link href="fixture.css" rel="stylesheet"><style>#root{height:480px}</style><div id="root"></div><script src="fixture.js"></script>');
    const run = spawnSync(appRequire('electron'), [path.join(__dirname,'thread-main.cjs'), '--user-data-dir='+folder, path.join(folder,'index.html')], { encoding:'utf8',timeout:30000 });
    if (run.error) throw run.error;
    assert.equal(run.status,0,run.stderr + run.stdout);
    assert.match(run.stdout,/Bounded thread verified/);
  } finally { rmSync(folder, { recursive:true,force:true,maxRetries:10,retryDelay:150 }); }
});
