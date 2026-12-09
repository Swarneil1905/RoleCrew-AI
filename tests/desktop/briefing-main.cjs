const assert = require('node:assert/strict');
const {EventEmitter} = require('node:events');
const {app} = require('electron');
const {startShell,setProtocolClient} = require('../../src/app/main/index.cjs');
const transport = new EventEmitter();
const run = {runId:'briefing-run',crewId:'sales',goal:'Check refunds',state:'completed',lastSeq:7};
const events = [
  ['message.user_posted',{kind:'user',id:'owner'},{to:'all',text:'Sales!D7 = 120'}],
  ['message.delta',{kind:'agent',id:'analyst'},{messageId:'m1',turnId:'a',text:'Unsupported forecast.'}],
  ['message.completed',{kind:'agent',id:'analyst'},{messageId:'m1',turnId:'a'}],
  ['turn.completed',{kind:'system'},{turnId:'a',stopReason:'completed'}],
  ['message.delta',{kind:'agent',id:'editor'},{messageId:'m2',turnId:'b',text:'Sales were 120 at Sales!D7.'}],
  ['message.completed',{kind:'agent',id:'editor'},{messageId:'m2',turnId:'b'}],
  ['turn.completed',{kind:'system'},{turnId:'b',stopReason:'completed'}]
].map(([type,actor,payload],i)=>({runId:run.runId,seq:i+1,type,actor,payload,at:'2026-11-28T12:00:00Z'}));
transport.request = async (method,params) => {
  if(method==='runs.list') return {runs:[run]};
  if(method==='crews.catalog') return {agentIds:[],agentModels:[],crewIds:[]};
  if(method==='inspector.spans') return {spans:[]};
  if(method==='events.unsubscribe') return {};
  if(method==='events.subscribe') {
    setTimeout(()=>transport.emit('batch',{method:'events.batch',params:{runId:run.runId,events:events.filter(e=>e.seq>params.afterSeq)}}),20);
    return {subscriptionId:'briefing-sub'};
  }
  throw new Error('Unexpected RPC '+method);
};
setProtocolClient(transport);
app.once('browser-window-created',(_,win)=>{
  win.webContents.once('did-finish-load',async()=>{
    const js=code=>win.webContents.executeJavaScript(code);
    const button=text=>'[...document.querySelectorAll("button")].find(b=>b.textContent==='+JSON.stringify(text)+')';
    async function until(code) {
      for(let i=0;i<700;i++){if(await js('Boolean('+code+')'))return;await new Promise(r=>setTimeout(r,30));}
      throw new Error('Missing '+code+' in '+await js('document.body.innerText'));
    }
    async function click(expr){await until(expr);await js(expr+'.click()');}
    try {
      await click("document.querySelector('.run-row')");
      await click(button('Briefing'));
      await until("document.querySelector('.briefing aside')?.textContent.includes('Sales!D7 = 120')");
      await click("document.querySelector('.briefing input[type=checkbox]')");
      await until('!'+button('Accept briefing')+'?.disabled');
      await click(button('Accept briefing'));
      await until("document.querySelector('.briefing footer')?.textContent.includes('Accepted on this device')");
      await click(button('Back to conversation'));await click(button('Briefing'));
      await until("document.querySelector('.briefing footer')?.textContent.includes('Accepted on this device')");
      await js("const draft=document.querySelector('.briefing select'); draft.value='message:m1'; draft.dispatchEvent(new Event('change',{bubbles:true}))");
      await until("document.querySelector('.briefing footer')?.textContent.includes('1 claim needs evidence')");
      assert.equal(await js(button('Accept briefing')+'.disabled'),true);
      console.log('Briefing review verified'); app.quit();
    } catch (e) {console.error(e);app.exit(1);}
  });
});
startShell();
