const assert = require('node:assert/strict');
const { app, nativeTheme } = require('electron');
// Capture the real window on Windows sessions without a hardware compositor.
app.disableHardwareAcceleration();
app.commandLine.appendSwitch('disable-gpu-compositing');
const { EventEmitter, once } = require('node:events');
const { mkdirSync, writeFileSync } = require('node:fs');
const path = require('node:path');
let operation = 'start Electron';
let failureShot = async () => {};
const timeout = setTimeout(async () => {
  console.error('Workbench walkthrough timed out during', operation);
  await Promise.race([failureShot(), new Promise(resolve => setTimeout(resolve, 2000))]).catch(() => {});
  app.exit(1);
}, 55000);
const requests = [];
const runs = [];
const journals = {}; // runId -> recorded events a fresh subscription replays after afterSeq.
let listError = '';
const transport = new EventEmitter();
const preview = { previewId: 'preview-1', agentId: 'Analyst', provider: 'ollama', model: 'test-model',
  endpoint: 'http://localhost:11434', packet: '  owner-entered test prompt\nsecond line <&>',
  consentScope: 'exact-test-consent', estTokensIn: 6, estTokensOut: 10, estUsd: null };
const event = (seq, type, payload) => ({ seq, type, payload, actor: { kind: 'system' }, at: '2026-11-27T14:00:00Z' });
let catalog = { crewIds: ['sales'], agentIds: [], agentModels: [] };
const crewFiles = {
  sales: 'name: sales\nmode: delegation\nmain: {agent: analyst, access: write}\nsubagents: []\n',
  support: 'name: support\nmode: delegation\nmain: {agent: writer, access: write}\nsubagents: [{agent: analyst}]\n'
};
const crewDelays = {}; // crewId -> milliseconds before crews.get answers.
const bigSpans = []; // inspector.spans for big-run.
const faults = {}; // runId -> { subscribe, spans }: 'slow', 'fail' or 'empty', for panel states.
const pause = ms => new Promise(resolve => setTimeout(resolve, ms));
const inbox = []; // Pending approvals across runs for approvals.list.
const library = []; // Agent files for agents.list.
function emitEvents(events) {
  transport.emit('batch', { method: 'events.batch', params: { runId: 'test-run', events } });
}
transport.request = async (method, params) => {
  requests.push({ method, params });
  if (method === 'inspector.spans' && faults[params.runId]) {
    const fault = faults[params.runId].spans;
    if (fault === 'slow') await pause(1500);
    if (fault === 'fail') throw new Error('Trace unavailable');
    if (fault === 'empty') return { spans: [] };
  }
  if (method === 'inspector.spans' && params.runId === 'big-run' && !params.writeLocalFile) return { spans: bigSpans };
  if (method === 'inspector.spans') {
    if (params.writeLocalFile) return {spans:[],localFile:'local-trace.json'};
    const span = {spanId:'turn',parentSpanId:null,name:'invoke_agent',startedAt:'2026-11-27T14:00:00Z',endedAt:'2026-11-27T14:00:01Z',attributes:[],events:[]};
    return {spans:[span,{...span,spanId:'call',parentSpanId:'turn',name:'chat',
      attributes:[{key:'gen_ai.usage.input_tokens',value:'8'},{key:'rolecrew.cost.usd',value:'0.002'},{key:'rolecrew.preview.id',value:'trace-preview'},{key:'rolecrew.artifact.hash',value:'trace-artifact'}],
      events:[{seq:2,type:'message.completed',at:span.endedAt}]},
      {...span,spanId:'handoff-span',parentSpanId:'turn',name:'handoff',events:[{seq:20,type:'rolecrew.handoff.started',at:span.startedAt}]}]};
  }
  if (method === 'inspector.blob' && params.previewId === 'trace-preview') return {content:'Approved test input'};
  if (method === 'inspector.blob') return {content:'Test artifact content'};
  if (method === 'runs.export') return params.replay ? {artifactId:'replay.json',replayedTurns:2} : {artifactId:'transcript.json'};
  if (method === 'system.checks') return { checks: [] };
  if (method === 'runs.list') {
    if (listError) throw new Error(listError);
    return { runs };
  }
  if (method === 'crews.catalog') return catalog;
  if (method === 'connections.list') return { connections: [
    { connectionId: 'ollama', provider: 'ollama', endpoint: 'http://localhost:11434', credentialStored: false },
    { connectionId: 'anthropic', provider: 'anthropic', endpoint: 'https://api.anthropic.com', credentialStored: true },
    { connectionId: 'codex', provider: 'codex', endpoint: '', credentialStored: false }] };
  if (method === 'connections.test') return params.connectionId === 'codex'
    ? { reachable: false, message: 'Codex is not signed in.' } : { reachable: true, message: 'Reachable.' };
  if (method === 'crews.validate') return { errors: [] };
  if (method === 'crews.save') {
    await new Promise(resolve => setTimeout(resolve, crewDelays.save ?? 0));
    crewFiles[params.crewId] = params.yaml;
    return {};
  }
  if (method === 'crews.get') {
    await new Promise(resolve => setTimeout(resolve, crewDelays[params.crewId] ?? 0));
    requests.findLast(request => request.params === params).answered = true; // Lets walkthroughs wait for a delayed load.
    return { crewId: params.crewId, yaml: crewFiles[params.crewId] };
  }
  if (method === 'runs.start') {
    const run = { runId: 'test-run', crewId: params.crewId, goal: params.goal, state: 'awaiting_approval', lastSeq: 2 };
    runs.push(run); return run;
  }
  if (method === 'approvals.decide' && params.approvalId.startsWith('keys-')) {
    const journal = journals['keys-run'];
    const decided = { seq: journal.length + 1, at: '2026-11-28T09:05:00Z', type: 'rolecrew.approval.decided', actor: { kind: 'user', id: 'owner' },
      payload: { approvalId: params.approvalId, decision: params.decision, ...(params.note ? { note: params.note } : {}) } };
    journal.push(decided);
    setTimeout(() => transport.emit('batch', { params: { runId: 'keys-run', events: [decided] } }));
    return {};
  }
  if (method === 'events.subscribe' && faults[params.runId]?.subscribe === 'fail') throw new Error('Journal unavailable');
  if (method === 'events.subscribe' && faults[params.runId]?.subscribe === 'slow') await pause(1500);
  if (method === 'events.subscribe') {
    if (params.runId === 'test-run') emitEvents([event(1, 'rolecrew.dispatch.previewed', preview)]);
    const replay = (journals[params.runId] ?? []).filter(item => item.seq > params.afterSeq);
    if (replay.length) setTimeout(() => transport.emit('batch', { params: { runId: params.runId, events: replay } }));
    return { subscriptionId: params.runId };
  }
  if (method === 'events.unsubscribe') return {};
  if (method === 'approvals.list') return { approvals: inbox.filter(item => !params.runId || item.runId === params.runId) };
  if (method === 'preview.get') return params.previewId === preview.previewId ? preview : { ...preview, previewId: params.previewId };
  if (method === 'agents.list') return { agents: library };
  if (method === 'crews.list') return { crews: Object.entries(crewFiles).map(([crewId, yaml]) => ({ crewId, yaml })) };
  if (method === 'agents.validate') return { errors: /\ndescription: /.test(params.markdown) ? []
    : [{ path: 'description', message: 'An agent needs a description.', fix: 'Add a description line to the header.' }] };
  if (method === 'agents.save') return { agentId: params.agentId };
  if (method === 'approvals.decide' && inbox.some(item => item.approvalId === params.approvalId)) {
    const item = inbox.splice(inbox.findIndex(entry => entry.approvalId === params.approvalId), 1)[0];
    runs.find(run => run.runId === item.runId).pendingApprovals--;
    return {};
  }
  if (method === 'approvals.decide') {
    runs[0].state = 'running';
    emitEvents([event(2, 'run.state_changed', { from: 'awaiting_approval', to: 'running', reason: 'Owner approved' })]);
    return {};
  }
  if (['runs.pause', 'runs.resume', 'runs.stop'].includes(method)) {
    const run = runs.find(run => run.runId === params.runId);
    run.state = { 'runs.pause': 'paused', 'runs.resume': 'running', 'runs.stop': 'cancelled' }[method];
    if (method === 'runs.stop' && run.runId === 'test-run') Object.assign(run, {
      endReason: 'owner_stopped', endDetail: 'You stopped the run.', appliedChanges: 1,
      appliedBranches: ['rolecrew/test-run/lead'], plainFolder: false
    });
    return run;
  }
  if (method === 'runs.accept') {
    const run = runs.find(run => run.runId === params.runId);
    Object.assign(run, { endReason: 'accepted', endDetail: 'You kept 1 change. You stopped the run. Changes stay on branch rolecrew/test-run/lead.' });
    return run;
  }
  if (method === 'system.ping') return {};
  // QA-09: New run checks each folder when it appears; the fixture's folders are repositories on main.
  if (method === 'workspaces.open') return { workspaceId: 'ws-' + params.path.length, path: params.path, branch: 'main', files: [], isRepository: true };
  if (method === 'connections.list') return { connections: [{ connectionId: 'ollama', provider: 'ollama', endpoint: 'http://localhost:11434',
    credentialStored: false, credentialChangedAt: null }] };
  if (method === 'models.list') return { models: [{ connectionId: 'ollama', modelId: 'test-model', name: 'test-model', provider: 'Ollama', location: 'local',
    contextWindow: null, supportsTools: null, supportsVision: null, inputPerMillion: null, outputPerMillion: null, priceSource: 'unknown', priceAsOf: null, enabled: true }] };
  if (method === 'connections.test') return { connectionId: params.connectionId, reachable: true, modelCount: 0, message: 'Ollama is reachable with 0 models.' };
  throw new Error(`Unexpected test request: ${method}`);
};
const { startShell, setProtocolClient } = require('../../src/app/main/index.cjs');
setProtocolClient(transport);
app.once('browser-window-created', (_event, window) => {
  window.show();
  const contents = window.webContents;
  contents.once('did-finish-load', async () => {
    const js = (expression, label = expression) => {
      operation = label;
      return contents.executeJavaScript(expression).catch(error => { throw new Error(error.message + " <- " + String(expression).slice(0, 160)); });
    };
    // Keep what the window showed when the walkthrough failed, for the CI artifacts.
    failureShot = async () => { mkdirSync(path.resolve(__dirname, '../../artifacts/workbench'), { recursive: true });
      writeFileSync(path.resolve(__dirname, '../../artifacts/workbench/failure.png'), (await contents.capturePage()).toPNG()); };
    const until = expression => js(`new Promise((resolve,reject)=>{const start=Date.now();function check(){if(${expression})resolve(true);else if(Date.now()-start>20000)reject(new Error('Timed out: '+${JSON.stringify(expression)}));else setTimeout(check,20)}check()})`, expression);
    const runTab = name => js(`[...document.querySelectorAll('.run-frame-head [role=tab]')].find(tab => tab.textContent.startsWith(${JSON.stringify(name)})).click()`);
    const newRunShown = "!!document.querySelector('.new-run') && !document.querySelector('.new-run').closest('[hidden]')";
    const click = text => js(`[...document.querySelectorAll('button')].find(b=>b.textContent.trim()===${JSON.stringify(text)}).click()`);
    const key = (key, ctrlKey = false) => js(`document.activeElement.dispatchEvent(new KeyboardEvent('keydown',{key:${JSON.stringify(key)},ctrlKey:${ctrlKey},bubbles:true,cancelable:true}))`);
    try {
      await until("document.querySelector('.launch-home .launch-recent')");
      assert.equal(await js("!!document.querySelector('.sidebar')"), false);
      assert.deepEqual(await js("[...document.querySelectorAll('nav.rc-rail [data-section]')].map(item => item.dataset.section)"),
        ['home', 'runs', 'review', 'crews', 'connections', 'settings']);
      assert.equal(await js("document.querySelector('.rc-titlebar .rc-command')?.getAttribute('aria-keyshortcuts')"), 'Control+K');
      await click('View all');
      await until(`document.querySelector('.sidebar-note')?.textContent.includes('No runs yet')`);
      const scheme = "getComputedStyle(document.documentElement).colorScheme";
      // Capture explicit Dark before testing Match Windows, even on a light desktop (#316).
      nativeTheme.themeSource = "light";
      assert.equal(await js("document.documentElement.dataset.theme"), "dark", "a fresh Workbench profile starts dark");
      await until(scheme + " === 'dark'");
      const screenshotDir = path.resolve(__dirname, '../../artifacts/workbench');
      mkdirSync(screenshotDir, { recursive: true });
      // Wait for View all to paint the sidebar before capturing the window.
      await js('document.fonts.ready.then(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(() => resolve(true)))))');
      writeFileSync(path.join(screenshotDir, 'dark-1280.png'), (await contents.capturePage()).toPNG());
      await js(`document.querySelector('[aria-label="Settings"]').click()`);
      await click('Appearance');
      await js(`document.querySelector('[data-choice="system"]').click()`);
      await until("document.documentElement.dataset.theme === 'system'");
      await js(`document.querySelector('[data-section="home"]').click()`);
      await click('View all');
      await until("document.querySelector('.sidebar')");
      await until(scheme + " === 'light'");
      nativeTheme.themeSource = "dark";
      await until(scheme + " === 'dark'");
      // F6 regions (RD-05: the tab strip and bottom panel are gone).
      assert.deepEqual(await js(`[...document.querySelectorAll('[data-focus-region]')].map(e => e.getAttribute('aria-label') || e.tagName.toLowerCase())`),
        ['Sections', 'Runs sidebar', 'main', 'Status bar']);
      await js("document.querySelector('.rc-rail button').focus()");
      await key('b', true);
      assert.equal(await js(`!!document.querySelector('.sidebar')`), false);
      await key('b', true);
      await js(`document.querySelector('[aria-label="Resize sidebar"]').focus()`);
      await key('ArrowRight');
      await until(`document.querySelector('[aria-label="Resize sidebar"]').getAttribute('aria-valuenow')==='256'`);
      assert.equal(await js(`JSON.parse(localStorage.getItem('rolecrew.workbench.layout.v1')).sidebarWidth`), 256);
      await js(`localStorage.setItem('rolecrew.workspaces.recent.v1', JSON.stringify(['test workspace']))`);
      operation = 'reload Workbench';
      const reloaded = once(contents, 'did-finish-load');
      contents.reload();
      await reloaded;
      await until("document.querySelector('.launch-home .launch-recent')");
      // View all must focus the filter when the sidebar mounts, before the next keyboard action.
      const focusedOnOpen = await js(`new Promise(resolve => {
        const observer = new MutationObserver(() => {
          const filter = document.querySelector('.runs-list input');
          if (!filter) return;
          observer.disconnect();
          resolve(document.activeElement === filter);
        });
        observer.observe(document.body, { childList: true, subtree: true });
        document.querySelector('.launch-recent .launch-link').click();
      })`);
      assert.equal(focusedOnOpen, true, 'View all focuses Filter runs when the sidebar appears');
      await until(`document.querySelector('[aria-label="Resize sidebar"]')?.getAttribute('aria-valuenow')==='256'`);
      // RD-05: v0.3 has no bottom panel; Ctrl+J does nothing.
      await key('j', true);
      assert.equal(await js(`!!document.querySelector('.bottom-panel, [aria-label="Resize bottom panel"]')`), false);
      await js(`document.querySelector('.rc-rail button').focus()`);
      await key('F6');
      assert.equal(await js(`document.activeElement.closest('[data-focus-region]').getAttribute('aria-label')`), 'Runs sidebar');
      // RD-08: Home offers four suggestions. Ctrl+N opens the full form without a tab strip.
      assert.equal(await js("!!document.querySelector('#Editor-body .home') && !document.querySelector('.new-run') && !document.querySelector('.home-crews')"), true);
      assert.equal(await js("document.querySelectorAll('.launch-suggestions button').length"), 4);
      await key('n', true);
      await until(newRunShown);
      assert.equal(await js("!!document.querySelector('.editor-tabs')"), false, 'v0.3 has no editor tab strip');
      assert.equal(await js("!document.querySelector('#Editor-body .home')"), true);
      // RD-04: each rail item opens from the keyboard, shows as current and keeps a visible focus ring. Home also closes
      // New run (the draft tab stays), so Home, not Runs, is on afterwards.
      const enter = () => { for (const type of ['keyDown', 'char', 'keyUp']) contents.sendInputEvent({ type, keyCode: type === 'char' ? '\r' : 'Enter' }); };
      contents.focus();
      for (const [section, ready] of [['review', "document.querySelector('main h1')?.textContent === 'Review'"],
        ['crews', "document.querySelector('main h1')?.textContent === 'Crews'"], ['connections', "document.querySelector('main h1')?.textContent === 'Models'"],
        ['settings', "!!document.querySelector('.settings-nav')"], ['home', "!!document.querySelector('#Editor-body .home')"]]) {
        await js(`document.querySelector('.rc-rail [data-section=${section}]').focus()`);
        enter();
        await until(`document.querySelector('.rc-rail [data-section=${section}]').getAttribute('aria-pressed') === 'true' && ${ready}`);
        assert.equal(await js(`document.activeElement.matches('.rc-rail [data-section=${section}]:focus-visible')`), true, section + ' keeps a visible focus ring');
      }
      assert.deepEqual(await js("['home', 'runs'].map(id => document.querySelector('.rc-rail [data-section=' + id + ']').getAttribute('aria-pressed'))"),
        ['true', 'false'], 'Home, not Runs, is on once Home has closed New run');
      await key('n', true);
      await until(newRunShown);
      await js(`for (const [selector,value] of [['.new-run textarea','owner-entered test prompt']]) { const element=document.querySelector(selector);const setter=Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set;setter.call(element,value);element.dispatchEvent(new Event('input',{bubbles:true})); }`);
      await js("document.querySelector('.rc-rail [data-section=home]').click()");
      await until("!!document.querySelector('#Editor-body .home')");
      await key('n', true);
      await until("document.querySelector('.new-run textarea')?.value === 'owner-entered test prompt'"); // a plain New run keeps the draft
      await click('Native');
      await until("document.querySelector('.analyst .new-run textarea')?.value === 'owner-entered test prompt'");
      await js("document.querySelector('.native-nav [data-section=runs]').click()");
      await until("document.querySelector('.analyst-runs table')");
      await js("document.querySelector('.native-commands .rc-btn--primary').click()");
      await until("document.querySelector('.analyst .new-run textarea')?.value === 'owner-entered test prompt'");
      await js('document.querySelector("nav button[aria-label=Settings]").click()');
      await click('Appearance');
      await js(`document.querySelector('[data-choice="workbench"]').click()`);
      await js('document.querySelector("nav button[aria-label=Crews]").click()');
      await until("document.querySelector('.board-list > button[aria-pressed=true]')");
      await js("document.querySelector('.rc-rail [data-section=crews]').focus()");
      await key('F6');
      assert.equal(await js("document.activeElement.closest('main') !== null && !document.activeElement.closest('[hidden]')"), true);
      await js('document.querySelector("nav button[aria-label=Runs]").click()');
      assert.equal(await js("document.querySelector('.new-run textarea').value"), 'owner-entered test prompt');
      assert.match(await js("document.querySelector('.launch-options [aria-label^=Workspace]').textContent"), /test workspace/);
      await js(`document.querySelector('.new-run textarea').focus()`);
      await key('b', true);
      assert.equal(await js("JSON.parse(localStorage.getItem('rolecrew.workbench.layout.v1')).sidebarOpen"), true, 'Typing must not trigger Workbench shortcuts');
      await until(`[...document.querySelectorAll('.launch-choices button')].some(card => card.getAttribute('aria-label') === 'sales')`);
      await js(`[...document.querySelectorAll('.launch-choices button')].find(card => card.getAttribute('aria-label') === 'sales').click()`);
      await until("document.querySelector('.launch-summary h2')?.textContent === 'Ready to start' && document.querySelector('.launch-summary')?.textContent.includes('sales')");
      await js("document.querySelector('.launch-form').requestSubmit()");
      await until(`!!document.querySelector('.run-frame-conversation .run-conversation .thread-row .approval-card')`);
      assert.deepEqual(await js("[...document.querySelectorAll('.run-frame-head [role=tab]')].map(tab => tab.id)"),
        ['Run-thread', 'Run-diff', 'Run-ledger', 'Run-inspector']);
      assert.equal(await js("!!document.querySelector('.run-frame-conversation .rc-composer textarea')"), true);
      assert.equal(requests.find(request => request.method === 'runs.start').params.crewFile, 'sales');
      assert.match(await js(`document.querySelector('.approval-card').textContent`), /Price unknown/);
      assert.equal(await js(`!!document.querySelector('.run-frame-title [aria-label="Run spend"]')`), false, 'no duplicate spend in the title row');
      await runTab('Trace');
      await until("document.querySelectorAll('.span-list button').length === 3");
      assert.equal(await js("document.querySelector('.run-frame-trace-views [aria-pressed=true]').textContent"), 'Spans', 'Trace opens on its spans');
      await js("document.querySelectorAll('.span-list button')[1].click()");
      await until("document.querySelector('.span-details').innerText.includes('Reply finished') && !!document.querySelector('.span-details [title=\"message.completed\"]')");
      // What was sent and what came back show without a click (UI-56).
      await until("document.querySelector('.span-details [aria-label=\"What was sent\"]')?.textContent === 'Approved test input'");
      await until("document.querySelector('.span-details [aria-label=\"Returned\"]')?.textContent === 'Test artifact content'");
      await click('Export transcript'); await until("document.querySelector('.run-inspector output')?.textContent.includes('transcript.json')");
      await click('Replay with fake agents'); await until("document.querySelector('.run-inspector output')?.textContent.includes('Replayed 2 turns')");
      await click('Save trace'); await until("document.querySelector('.run-inspector output')?.textContent.includes('local-trace.json')");
      await runTab('Crew');
      await until("!!document.querySelector('.run-frame-conversation [data-packet]')");
      await js(`document.querySelector('[data-packet]').focus()`);
      await click('Show what will be sent');
      await until(`!!document.querySelector('dialog[open] pre')`);
      assert.equal(await js(`document.querySelector('dialog pre').textContent`), preview.packet);
      assert.match(await js(`document.querySelector('dialog').textContent`), /contains text only/);
      await key('Enter', true);
      assert.equal(requests.some(request => request.method === 'approvals.decide'), false);
      await click('Close');
      await until(`document.activeElement.matches('[data-packet]')`);
      await js(`document.querySelector('.approval-card').closest('article').focus()`);
      await key('Enter', true);
      // RD-05 part 3: once settled, the run's dispatch leaves the conversation; what was sent stays in Trace.
      await until(`!document.querySelector('.run-frame-conversation .approval-card')`);
      assert.deepEqual(requests.find(request => request.method === 'approvals.decide').params, { approvalId: 'preview-1', decision: 'approve', note: 'exact-test-consent' });
      emitEvents([
        event(3, 'rolecrew.ledger.updated', {section:'plan', op:'set', value:JSON.stringify({id:'trace',text:'Trace sales receipts',owner:'analyst'})}),
        event(4, 'rolecrew.ledger.updated', {section:'progress', op:'set', value:JSON.stringify({steps:[{id:'trace',status:'done'}],stallCount:1,replans:0})}),
        event(5, 'rolecrew.ledger.updated', {section:'facts', op:'append', value:'Source is March sales'}),
        event(6, 'rolecrew.ledger.updated', {section:'decisions', op:'append', value:'Include refunds'}),
        {...event(7, 'rolecrew.usage.recorded', {turnId:'trace-turn',tokensIn:12,tokensOut:8,usd:'0.0125',priceStatus:'known'}), actor:{kind:'agent',id:'analyst'}}
      ]);
      // Crew activity and the full Plan tab share the same recorded plan.
      await until("document.querySelector('.run-activity [data-state=done]')?.textContent.includes('Trace sales receipts')");
      await runTab('Plan');
      await until("document.querySelector('.ledger-tab')?.innerText.includes('Done')");
      const ledger = await js("document.querySelector('.ledger-tab').innerText");
      for (const expected of ['owner-entered test prompt','Trace sales receipts','analyst','Source is March sales','Include refunds','$0.0125','20',
        '1 of 3']) assert.ok(ledger.includes(expected), expected);
      emitEvents([event(8, 'rolecrew.ledger.updated', {section:'progress', op:'set', value:JSON.stringify({steps:[{id:'trace',status:'done'}],stallCount:2,replans:0})})]);
      await until("document.querySelector('#ledger-plan')?.textContent.includes('2 of 3')");
      assert.equal(await js("document.querySelector('#ledger-plan').textContent"), 'PlanStalls 2 of 3', 'the stall count sits in the Plan heading');
      assert.equal(await js("document.querySelector('.ledger-steps li small').textContent"), 'analyst · Done');
      assert.match(await js("document.querySelector('.ledger-stall').textContent"), /At 3 the lead re-plans/);
      assert.match(await js("document.querySelector('.ledger-decisions').textContent"), /Include refundsAuthor unknown/,
        'an entry without an agent actor names no author');
      // An agent revises the goal and records a decision; the core then re-plans after three stalls.
      emitEvents([{...event(9, 'rolecrew.ledger.updated', {section:'goal', op:'set', value:'Trace and reconcile sales receipts'}), actor:{kind:'agent',id:'analyst'}},
        {...event(10, 'rolecrew.ledger.updated', {section:'decisions', op:'append', value:'Exclude test orders'}), actor:{kind:'agent',id:'analyst'}},
        {...event(11, 'rolecrew.ledger.updated', {section:'progress', op:'set', value:JSON.stringify({steps:[{id:'trace',status:'done'}],stallCount:0,replans:1})}),
          actor:{kind:'system',id:'rolecrew'}}]);
      await until("document.querySelector('.ledger-goal')?.textContent === 'Trace and reconcile sales receipts'");
      assert.match(await js("document.querySelector('.ledger-tab').innerText"), /Revised by analyst[\s\S]*Earlier goals \(1\)/);
      assert.match(await js("document.querySelector('.ledger-decisions').textContent"), /Exclude test ordersanalyst/);
      assert.equal(await js("document.querySelector('#ledger-plan').textContent"), 'PlanStalls 0 of 3');
      assert.match(await js("document.querySelector('.ledger-stall').textContent"), /already re-planned once; at 3 the run asks you/);
      writeFileSync(path.join(screenshotDir, 'live-ledger-tab.png'), (await contents.capturePage()).toPNG());
      await runTab('Crew');
      await until("document.querySelector('.run-activity [data-state=done]')?.textContent.includes('analyst')");
      assert.equal(await js("!!document.querySelector('.run-activity .rc-step-badge')"), false);
      assert.equal(await js("document.querySelector('.run-frame-head [role=tab][aria-selected=true]').textContent"), 'Crew');
      writeFileSync(path.join(screenshotDir, 'live-activity.png'), (await contents.capturePage()).toPNG());
      await click('Pause'); await until(`document.querySelector('.run-frame-title').textContent.includes('Paused')`);
      await click('Resume'); await until(`document.querySelector('.run-frame-title').textContent.includes('Running')`);
      runs.push({ runId: 'second-run', crewId: 'ollama:test-model', goal: 'Second independent run', state: 'running', lastSeq: 4 });
      await js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
      await until(`document.querySelectorAll('.run-row').length===2`);
      const detailTop = `document.querySelector('.run-detail').getBoundingClientRect().top`;
      const detailBefore = await js(detailTop);
      await click('Stop run');
      await until(`!!document.querySelector('.stop-confirm')`);
      assert.equal(await js(detailTop), detailBefore, 'The Workbench stop confirm does not push the run down (QA-12)');
      await js(`document.querySelectorAll('.run-row')[1].click()`);
      await until(`document.querySelector('.run-frame-title').textContent.includes('Second independent run')`);
      await until(`!document.querySelector('.run-activity .rc-step') && !!document.querySelector('.run-stage, #Run-body [role=status]')`);
      assert.equal(await js(`!!document.querySelector('.stop-confirm')`), false, 'Switching runs must discard the previous stop confirmation');
      assert.equal(requests.some(request => request.method === 'runs.stop'), false, 'Switching runs cannot stop either run');
      // Trace keeps what the bottom panel showed; the chosen view survives a reload, as the panel tab did.
      await runTab('Trace');
      await click('Output');
      const navigationReload = once(contents, 'did-finish-load');
      contents.reload();
      await navigationReload;
      await until("document.querySelector('.run-frame-title h1')?.textContent === 'Second independent run'");
      assert.equal(await js("document.querySelector('.run-frame-trace-views [aria-pressed=true]')?.textContent"), 'Output');
      await click('Spans'); await runTab('Crew'); // leave the run as the shared walkthroughs expect it
      await require('./palette-walkthrough.cjs')({ contents, js, until, key, requests });
      await require('./palette-identity-walkthrough.cjs')({ js, until, key, requests, runs, crewDelays, setCatalog: next => { catalog = next; },
        emit: events => transport.emit('batch', { params: events }),
        shot: async name => writeFileSync(path.join(screenshotDir, name), (await contents.capturePage()).toPNG()) });
      await require('./sidebar-walkthrough.cjs')({ js, until, key, requests, runs, emit: events => transport.emit('batch', { params: events }) });
      await require('./run-tabs-walkthrough.cjs')({ js, until, key, emit: events => transport.emit('batch', { params: events }) });
      await require('./keyboard-walkthrough.cjs')({ js, until, runs, journals, requests, contents,
        shot: async name => writeFileSync(path.join(screenshotDir, name), (await contents.capturePage()).toPNG()) });
      await require('./diff-walkthrough.cjs')({ js, until, contents, requests, emit: events => transport.emit('batch', { params: events }) });
      await require('./panel-walkthrough.cjs')({ js, until, runs, journals, faults, requests, emit: events => transport.emit('batch', { params: events }),
        shot: async name => writeFileSync(path.join(screenshotDir, name), (await contents.capturePage()).toPNG()) });
      await require('./review-agents-walkthrough.cjs')({ js, until, runs, faults, inbox, library, crewFiles, requests,
        emit: events => transport.emit('batch', { params: events }),
        shot: async name => writeFileSync(path.join(screenshotDir, name), (await contents.capturePage()).toPNG()) });
      await require('./approval-review-walkthrough.cjs')({ js, until, key, runs, journals, requests,
        emit: events => transport.emit('batch', { params: events }),
        shot: async name => writeFileSync(path.join(screenshotDir, name), (await contents.capturePage()).toPNG()) });
      await require('./status-walkthrough.cjs')({ js, until, runs, win: window, contents,
        shot: async name => writeFileSync(path.join(screenshotDir, name), (await contents.capturePage()).toPNG()) });
      await click('Pause');
      await until(`document.querySelector('.run-frame-title').textContent.includes('Paused')`);
      assert.deepEqual(requests.filter(request => request.method === 'runs.pause').at(-1).params, { runId: 'second-run' });
      await require('./inspector-walkthrough.cjs')({ js, until, runs, bigSpans, contents,
        shot: async name => writeFileSync(path.join(screenshotDir, name), (await contents.capturePage()).toPNG()) });
      await js(`document.querySelector('.run-row').click()`);
      await until(`document.querySelector('.run-frame-title').textContent.includes('Owner-entered test prompt')`);
      assert.equal(await js(`!!document.querySelector('.stop-confirm')`), false);
      // RD-05: the run frame fills the editor and never scrolls as a whole, so the header's Stop run is always in view.
      assert.equal(await js(`(()=>{const b=[...document.querySelectorAll('.run-frame-title button')].find(b=>b.textContent==='Stop run');const r=b.getBoundingClientRect();return r.top>=0&&r.bottom<innerHeight;})()`), true);
      assert.equal(await js("getComputedStyle(document.querySelector('.editor-main')).overflow"), 'hidden');
      for (const [section, view] of [['settings', 'Settings'], ['connections', 'Models']]) {
        await js(`document.querySelector('[data-section="${section}"]').click()`);
        await until(`document.querySelector('main h1')?.textContent==='${view}'`);
        // The run header belongs to the run tab (UI-39): other views have none.
        assert.equal(await js(`!!document.querySelector('.run-frame-title')`), false, 'No run header in ' + view);
      }
      await js(`document.querySelector('[aria-label="Runs"]').click()`);
      await click('Stop run'); await click('Keep running');
      assert.equal(requests.some(request => request.method === 'runs.stop'), false);
      await click('Stop run'); await click('Confirm stop'); await until(`document.querySelector('.run-frame-title').textContent.includes('Stopped')`);
      // A finished run's header offers Export transcript, never a disabled Pause or Stop. Run again sits under the thread.
      await until(`[...document.querySelectorAll('.run-frame-title button')].map(b => b.textContent).join('|') === 'Export transcript'`);
      await until("document.querySelector('.run-ending')?.textContent.includes('Keep changes')");
      await click('Keep changes');
      await until("document.querySelector('.merge-commands button')");
      // Use a disposable clipboard for the local walkthrough. Hosted Windows exercises the OS clipboard.
      if (!process.env.GITHUB_ACTIONS) await js(`document.execCommand = command => {
        if (command !== 'copy') throw new Error(command);
        window.copySelection = window.getSelection().toString();
        const clipboardData = new DataTransfer();
        document.dispatchEvent(new ClipboardEvent('copy', {clipboardData, cancelable:true}));
        window.testCopied = clipboardData.getData('text/plain') || window.copySelection; return true;
      }; undefined`);
      else { window.focus(); contents.focus(); }
      // Like the menu Ctrl+C check, allow the Windows clipboard to catch up to the renderer.
      const checkCopy = async expected => {
        if (!process.env.GITHUB_ACTIONS) return assert.equal(await js('window.testCopied'), expected);
        const { clipboard } = require('electron');
        for (let tries = 50; tries && clipboard.readText() !== expected; tries--) await pause(40);
        const actual = clipboard.readText();
        assert.ok(actual === expected, 'Expected ' + expected + ' on the Windows clipboard. Length ' + actual.length +
          ', matches after trimming ' + (actual.trim() === expected) + ', document focus ' + await js('document.hasFocus()') +
          ', copy event saw command ' + await js('window.copiedSelectionMatches === true'));
      };
      await js(`document.addEventListener('copy', () => {
        window.copiedSelectionMatches = window.getSelection().toString() === 'git merge -- rolecrew/test-run/lead';
      }, { once: true });
      document.querySelector('.merge-commands button').focus()`);
      await until("document.activeElement.matches('.merge-commands button')");
      enter();
      await until("document.querySelector('.merge-commands button')?.textContent === 'Copied' || document.querySelector('.run-ending [role=alert]')");
      assert.equal(await js("document.querySelector('.merge-commands button').textContent"), 'Copied');
      await checkCopy('git merge -- rolecrew/test-run/lead');
      if (!process.env.GITHUB_ACTIONS) {
        assert.equal(await js('window.copySelection'), 'git merge -- rolecrew/test-run/lead');
        assert.equal(await js('window.getSelection().toString()'), '');
        await js("window.savedCopy = document.execCommand; document.execCommand = () => false; undefined");
        await js("document.querySelector('.merge-commands button').click()");
        await until("document.querySelector('.run-ending [role=alert]')?.textContent.includes('Select it')");
        assert.equal(await js('window.getSelection().toString()'), 'git merge -- rolecrew/test-run/lead');
        assert.equal(await js("document.querySelector('.merge-commands button').textContent"), 'Copy merge command');
        await js("document.execCommand = window.savedCopy; undefined");
      }
      // RD-05: no tabs to close; the runs list switches runs.
      await js(`document.querySelector('.run-row[data-run-id="second-run"]').click()`);
      await until(`document.querySelector('.run-frame-title')?.textContent.includes('Second independent run')`);
      await runTab('Trace');
      await click('Output');
      transport.emit('batch', {params:{runId:'second-run', events:[
        {seq:8, at:new Date().toISOString(), actor:{kind:'agent',id:'builder'},type:'tool.completed',
          payload:{turnId:'t',toolCallId:'build',name:'Build',ok:true,resultDigest:'receipt',text:'Compile source\n12 checks passed'}}
      ]}});
      await until(`document.querySelector('.agent-output pre')?.textContent.includes('12 checks passed')`);
      await js(`document.querySelector('[aria-label="Search output"]').focus()`);
      contents.sendInputEvent({ type:'keyDown', keyCode:'K' });
      contents.sendInputEvent({ type:'char', keyCode:'k' });
      contents.sendInputEvent({ type:'keyUp', keyCode:'K' });
      await until(`document.activeElement.matches('[aria-label="Search output"]') && document.activeElement.value === 'k'`);
      await until(`document.querySelector('.agent-output pre')?.textContent==='12 checks passed'`);
      await contents.executeJavaScript("[...document.querySelectorAll('button')].find(b=>b.textContent==='Copy matches').click()", true);
      await until(`document.querySelector('.output-controls [role=status]')?.textContent==='Copied.'`);
      await checkCopy('12 checks passed');
      await click('Spans'); await runTab('Crew'); // the run's view is shared with Native, which opens it next
      await js(`document.querySelector('.rc-rail [data-section=home]').click()`);
      await until(`document.querySelector('main h1')?.textContent==='What should your crew work on?'`);
      await js(`document.querySelector('[aria-label="Settings"]').click()`);
      await click('Native');
      await until(`document.documentElement.dataset.theme==='light'`);
      assert.equal(await js(scheme), "light", "explicit light overrides a dark system preference");
      window.setSize(1920, 1080);
      await until(`innerWidth>1600`);
      await js(`document.querySelector('nav[aria-label="Navigation pane"] button[aria-label="Runs"]').click()`);
      await until(`document.querySelector('table[aria-label="Recorded runs"] tbody')?.rows.length===2`);
      assert.match(await js(`document.querySelector('table').innerText`), /Second independent run/);
      // QA-12: Native has no manual Refresh; the table follows the core on its own.
      assert.equal(await js(`[...document.querySelectorAll('button')].some(b => b.textContent.trim() === 'Refresh')`), false, 'Native has no Refresh button');
      runs[0].state = 'awaiting_approval';
      await until(`document.querySelector('table tbody tr')?.innerText.includes('Needs you')`);
      await js(`document.querySelector('table tbody button').click()`);
      await until("document.querySelector('.native-summary h2 button')");
      await js("document.querySelector('.native-summary h2 button').click()");
      await until(`document.querySelector('[aria-label="Run detail"] .approval-card')`);
      const subscriptions = () => requests.filter(request => request.method === 'events.subscribe').length;
      const beforeSummary = subscriptions();
      await js("document.querySelector('table tbody button').click()");
      await until("document.querySelector('.native-summary h2 button')");
      await js("document.querySelector('.native-summary h2 button').click()");
      await until("document.querySelector('.run-detail .approval-card')");
      assert.equal(subscriptions(), beforeSummary, 'Expanding a summary keeps the recorded history');
      // The expanded run still has a status bar.
      assert.equal(await js(`[...document.querySelectorAll('.status-bar > [data-status]')].map(b => b.dataset.status).slice(0, 3).join()`), 'branch,state,crew');
      // QA-12: run actions sit in the run detail header, and the stop confirm opens over the page without moving it.
      assert.deepEqual(await js(`[...document.querySelectorAll('[aria-label="Run detail"] .run-heading [data-action]')].map(b => b.dataset.action)`), ['approval', 'stop']);
      assert.equal(await js(`!!document.querySelector('.run-toolbar [data-action]')`), false, 'No run actions outside the run detail in Native');
      const subtabsTop = `document.querySelector('.run-subtabs').getBoundingClientRect().top`;
      const before = await js(subtabsTop);
      await js(`document.querySelector('[aria-label="Run detail"] .run-heading [data-action="stop"]').click()`);
      await until(`!!document.querySelector('.stop-confirm')`);
      assert.equal(await js(subtabsTop), before, 'Opening the stop confirm does not move the page');
      assert.equal(await js(`document.activeElement.textContent`), 'Keep running', 'Focus starts on the safe choice');
      await key('Escape');
      await until(`!document.querySelector('.stop-confirm')`);
      assert.equal(await js(`document.activeElement.dataset.action`), 'stop', 'Escape returns focus to Stop run');
      assert.match(await js(`document.querySelector('.analyst-message[role="status"]').innerText`), /waiting for you[\s\S]*request in the conversation/i);
      assert.deepEqual(await js(`[...document.querySelectorAll('[aria-label="Run commands"] button')].map(b => b.textContent)`),
        ['Export', 'New run']);
      assert.ok(await js(`!!document.querySelector('[aria-label="Run commands"] input[aria-label="Search runs"]')`));
      assert.deepEqual(await js(`[...document.querySelectorAll('.run-subtabs [role=tab]')].map(b => b.textContent)`),
        ['Conversation', 'Changes', 'Plan', 'Trace']);
      await js(`document.querySelector('thead th:nth-child(2) button').click()`);
      await until(`document.querySelector('thead th:nth-child(2)').getAttribute('aria-sort') === 'descending'`);
      await js(`document.querySelector('thead th:nth-child(2) button').click()`);
      await until(`document.querySelector('thead th:nth-child(2)').getAttribute('aria-sort') === 'ascending'`);
      assert.equal(await js(`document.querySelector('.run-heading h1').innerText`), 'Owner-entered test prompt');
      await click('Show what will be sent');
      await until(`document.querySelector('dialog[open] pre')?.textContent === ${JSON.stringify(preview.packet)}`);
      await click('Close');
      listError = 'Run history temporarily unavailable';
      await until(`document.querySelector('.analyst-message[role="alert"]')?.innerText.includes('Run history temporarily unavailable')`);
      listError = '';
      await js(`document.querySelector('.analyst-message button').click()`);
      await until(`!document.querySelector('.analyst-message[role="alert"]')`);
      await js(`document.querySelectorAll('table tbody button')[1].click()`);
      await until("document.querySelector('.native-summary h2 button')");
      await js("document.querySelector('.native-summary h2 button').click()");
      await until(`document.querySelector('.run-heading h1')?.innerText==='Second independent run'`);
      assert.equal(await js(`!!document.querySelector('.analyst-message[role="status"]')`), false);
      runs[1].state = 'awaiting_approval';
      transport.emit('batch', {params:{runId:'second-run',events:[event(9, 'rolecrew.approval.requested',
        { approvalId:'period-question', kind:'ask_human', detail:'Which reporting period?', files:[] })]}});
      await until(`document.querySelector('.approval-form')?.innerText.includes('Your answer')`);
      assert.match(await js(`document.querySelector('.analyst-message[role="status"]').innerText`), /waiting for you/i);
      // UI-43: the bar states the request, Allow resolves it, and the confirmation can be dismissed.
      const bar = `document.querySelector('.analyst-message[role="status"]')`;
      inbox.push({ approvalId: 'bar-write', runId: 'second-run', agentId: 'lead', kind: 'write', previewId: 'bar-preview',
        files: ['Sales.cs', 'SalesChecks.cs'], detail: 'The first write in this run.' });
      Object.assign(runs[1], { state: 'running', pendingApprovals: 1 });
      transport.emit('batch', { params: { runId: 'second-run', events: [event(10, 'run.state_changed',
        { from: 'awaiting_approval', to: 'running', reason: 'Approval status changed' })] } });
      await until(`${bar}?.innerText.includes('wants to write 2 files.') && !${bar}.querySelector('button.primary').disabled`);
      assert.match(await js(`${bar}.innerText`), /Sales\.cs and SalesChecks\.cs[\s\S]*Review changes[\s\S]*Allow/);
      await js(`${bar}.querySelector('button.primary').click()`);
      await until(`${bar}?.innerText.includes('Allowed.')`);
      assert.deepEqual(requests.filter(request => request.method === 'approvals.decide').at(-1).params, { approvalId: 'bar-write', decision: 'approve' });
      await click('Dismiss');
      await until(`!${bar}`);
      Object.assign(runs[1], { state: 'awaiting_approval', pendingApprovals: 0 });
      transport.emit('batch', { params: { runId: 'second-run', events: [event(11, 'run.state_changed',
        { from: 'running', to: 'awaiting_approval', reason: 'Approval status changed' })] } });
      await until(`${bar}?.innerText.includes('waiting for you')`);
      operation = 'capture Native light screenshot';
      writeFileSync(path.join(screenshotDir, 'light-1920.png'), (await contents.capturePage()).toPNG());
      await require('./capture-layouts.cjs')({ contents, js, until, click });
      window.setSize(1024, 640);
      await until(`innerWidth<1100`);
      assert.equal(await js(`document.documentElement.scrollWidth > innerWidth`), false, 'Compact window must not overflow');
      contents.setZoomFactor(2);
      await until(`innerWidth<600`);
      assert.equal(await js(`document.documentElement.scrollWidth > innerWidth`), false, '200% zoom must not overflow: ' + await js(`[...document.querySelectorAll('body *')].filter(e => e.getBoundingClientRect().right > innerWidth + 1).slice(0, 4).map(e => e.className + ':' + Math.round(e.getBoundingClientRect().right)).join(' ') + ' w=' + innerWidth`));
      contents.setZoomFactor(1);
      await until(`innerWidth>900`);
      await js(`document.querySelector('[aria-label="Settings"]').click()`);
      await click('Appearance');
      // UI-51: Theme is three radio buttons that arrow keys move between; Text size sets the window zoom and Code font the
      // mono token. Both survive a reload.
      assert.deepEqual(await js(`[...document.querySelectorAll('[role=radiogroup][aria-label=Theme] [role=radio]')].map(r => r.textContent)`),
        ['Dark', 'Light', 'Match Windows']);
      await js(`document.querySelector('[role=radiogroup][aria-label=Theme] [aria-checked=true]').focus()`);
      const themeBefore = await js(`document.activeElement.textContent`);
      await key('ArrowRight');
      await until(`document.activeElement.getAttribute('aria-checked') === 'true' && document.activeElement.textContent !== '${themeBefore}'`);
      assert.equal(await js(`[...document.querySelectorAll('[role=radiogroup][aria-label=Theme] [tabindex="0"]')].length`), 1, 'one tab stop');
      const choose = (id, value) => js(`{ const s = document.getElementById('setting-${id}');
        Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value').set.call(s, '${value}'); s.dispatchEvent(new Event('change', { bubbles: true })); }`);
      const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
      const zoomed = async factor => { for (let tries = 100; tries && Math.abs(contents.getZoomFactor() - factor) > 0.001; tries--) await wait(30);
        assert.equal(Math.round(contents.getZoomFactor() * 100), Math.round(factor * 100), 'zoom factor'); };
      const mono = `getComputedStyle(document.documentElement).getPropertyValue('--type-mono-font-family').trim()`;
      await choose('textSize', '125'); await choose('codeFont', 'consolas');
      await zoomed(1.25); await until(`${mono}.startsWith('Consolas')`);
      const settingsReload = once(contents, 'did-finish-load');
      contents.reload();
      await settingsReload;
      await until(`${mono}.startsWith('Consolas')`); await zoomed(1.25);
      await js(`window.rolecrewWindow.zoomIn()`);
      await zoomed(1.2 ** (Math.log(1.25) / Math.log(1.2) + 0.5));
      await js(`window.rolecrewWindow.zoomReset()`);
      await zoomed(1.25);
      await js(`document.querySelector('[aria-label="Settings"]').click()`);
      await click('Appearance');
      await choose('textSize', '100'); await choose('codeFont', 'jetbrains');
      await zoomed(1); await until(`${mono}.startsWith('"JetBrains Mono"')`);
      await click('Reset layout');
      await until(scheme + " === 'dark' && document.documentElement.dataset.theme === 'dark'");
      assert.equal(await js(`!!document.querySelector('[aria-label="Resize sidebar"]')`), false, 'Settings owns the full editor');
      await js(`document.querySelector('[data-section="runs"]').click()`);
      await until(`document.querySelector('[aria-label="Resize sidebar"]').getAttribute('aria-valuenow')==='240'`);
      await js(`document.querySelector('[data-section="connections"]').click()`);
      await until(`document.querySelector('main h1')?.textContent==='Models' && document.querySelector('[data-provider-row=ollama]')`);
      assert.equal(await js(`document.documentElement.scrollWidth > innerWidth`), false);
      console.log('Workbench interactions verified'); clearTimeout(timeout); app.exit(0);
    } catch (error) {
      console.error(error);
      // Keep what the window showed when the walkthrough failed, for the CI artifacts.
      await failureShot().catch(() => {});
      app.exit(1);
    }
  });
});
startShell();



