const { app, BrowserWindow } = require('electron');
const assert = require('node:assert/strict');

app.whenReady().then(async () => {
  const win = new BrowserWindow({ show:false, width:1000, height:600, webPreferences:{backgroundThrottling:false} });
  const evaluate = script => win.webContents.executeJavaScript(script);
  async function until(script) {
    const deadline = Date.now()+7000;
    while (Date.now()<deadline) {
      if (await evaluate(script)) return;
      await new Promise(resolve=>setTimeout(resolve,30));
    }
    throw new Error('Timed out: '+script+' | '+await evaluate('document.body.innerText.slice(-400)'));
  }
  try {
    await win.loadFile(process.argv.at(-1));
    await until("document.body.innerText.includes('Entry 9999')");
    assert.ok(await evaluate("document.querySelectorAll('.thread-row').length < 60"));
    await evaluate("const log=document.querySelector('[role=log]'); log.scrollTop=0; log.dispatchEvent(new Event('scroll'));");
    await until("document.body.innerText.includes('Entry 0')");
    await evaluate('window.appendActivity()');
    await until("document.querySelector('.thread-follow') !== null");
    assert.equal(await evaluate("document.querySelector('[role=log]').scrollTop"),0);
    await evaluate("document.querySelector('.thread-follow').click()");
    await until("document.body.innerText.includes('Later entry')");
    await evaluate("Array.from(document.querySelectorAll('button')).find(b=>b.textContent==='Tools').click()");
    await until("document.querySelector('button[aria-expanded=false]') !== null");
    // QA-06: the call shows where it looked; the digest stays in the Inspector.
    const expandedCall = "Array.from(document.querySelectorAll('li strong')).some(s=>s.textContent==='read_file \u00b7 notes/input.md')";
    assert.equal(await evaluate(expandedCall),false);
    await evaluate("document.querySelector('button[aria-expanded=false]').click()");
    await until(expandedCall);
    assert.equal(await evaluate("document.body.innerText.includes('document-input')"),false);
    await evaluate("window.ask('a'); Array.from(document.querySelectorAll('button')).find(b=>b.textContent==='Needs you').click()");
    await until("document.querySelector('[data-approve]') !== null");
    const click = label => evaluate("Array.from(document.querySelectorAll('button')).find(b=>b.textContent===" + JSON.stringify(label) + ").click()");
    const keyboard = (key, ctrlKey = false, shiftKey = false) => evaluate(
      "document.activeElement.dispatchEvent(new KeyboardEvent('keydown'," + JSON.stringify({key,ctrlKey,shiftKey,bubbles:true,cancelable:true}) + "))");
    await click('Show what will be sent');
    await until("document.querySelector('dialog[open]') !== null");
    assert.equal(await evaluate("document.querySelector('dialog pre').textContent"), 'Analyze returns');
    assert.equal(await evaluate("document.querySelector('dialog li').textContent"), 'reports/output.csv');
    await click('Close');
    await evaluate("document.querySelector('.thread-row').focus()");
    await keyboard('Backspace',true,true);
    await until("document.activeElement?.tagName === 'TEXTAREA'");
    await keyboard('Enter',true);
    assert.equal(await evaluate("window.decisions.length"),0);
    const fill = value => evaluate("{ const el=document.querySelector('textarea'); Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set.call(el," + JSON.stringify(value) + ");el.dispatchEvent(new Event('input',{bubbles:true})); }");
    await fill('Use the draft folder.');
    await until("document.querySelector('.approval-form button[type=submit]').disabled === false");
    await click('Confirm rejection');
    await until("window.decisions.length === 1");
    assert.deepEqual(await evaluate('window.decisions[0]'), {approvalId:'a',decision:'reject',note:'Use the draft folder.'});
    await evaluate("window.ask('b')");
    await until("document.body.innerText.includes('Send the instruction to local')");
    await click('Always allow for this crew');
    assert.equal(await evaluate("window.decisions.length"),1);
    assert.equal(await evaluate("document.body.innerText.includes('rule-b')"), false);
    await click('Confirm crew rule');
    await until("window.decisions.length === 2");
    assert.deepEqual(await evaluate('window.decisions[1]'), {approvalId:'b',decision:'approve',consentScope:'scope-b',alwaysAllowRuleId:'rule-b'});
    await evaluate("window.ask('c')");
    await until("document.body.innerText.includes('Write report c')");
    await click('Edit instruction');
    await fill('Use the signed workbook.');
    await until("document.querySelector('.approval-form button[type=submit]').disabled === false");
    await click('Submit instruction');
    await until("window.decisions.length === 3");
    assert.deepEqual(await evaluate('window.decisions[2]'), {approvalId:'c',decision:'edit',note:'Use the signed workbook.'});
    await evaluate("window.ask('legacy',true)");
    await until("!!document.querySelector('[data-reject]')");
    assert.equal(await evaluate("document.querySelector('[data-reject]').textContent"), 'Reject');
    await click('Reject');
    assert.equal(await evaluate("!!document.querySelector('.approval-form textarea')"), false);
    assert.equal(await evaluate("window.decisions.length"),3);
    await click('Confirm rejection');
    await until("window.decisions.length === 4");
    assert.deepEqual(await evaluate('window.decisions[3]'), {approvalId:'packet-legacy',decision:'reject'});
    await evaluate('window.ownerQuestion()');
    await until("!!document.querySelector('.approval-form textarea')");
    await fill('Use March.');
    await click('Send answer');
    await until("window.decisions.length === 5");
    assert.deepEqual(await evaluate('window.decisions[4]'), {approvalId:'owner-question',decision:'approve',note:'Use March.'});
    console.log('Bounded thread verified');
    await evaluate("document.querySelector('#Run-diff').click()");
    await until("document.querySelector('.diff-viewport')?.getAttribute('aria-label')==='Unified patch for reports/a.txt'");
    assert.ok(await evaluate("[...document.querySelectorAll('.diff-row')].some(row => row.querySelector('.diff-del') && row.textContent.startsWith('40'))"));
    assert.ok(await evaluate("[...document.querySelectorAll('.diff-row')].some(row => row.querySelector('.diff-add') && row.textContent.includes('80'))"));
    await evaluate("Array.from(document.querySelectorAll('button')).find(b=>b.textContent==='Side by side').click()");
    await until("document.querySelector('.diff-viewport').getAttribute('aria-label').startsWith('Side-by-side')");
    await evaluate("document.querySelector('.diff-files').dispatchEvent(new KeyboardEvent('keydown',{bubbles:true,altKey:true,key:'ArrowDown'}))");
    await until("document.body.innerText.includes('Only the change counts were recorded')");
    assert.equal(await evaluate("!!document.querySelector('[aria-label=\"Close file changes\"]')"), false, 'The Diff tab has no overlay close button');
    await evaluate("document.querySelector('#Run-thread').click()");
    await until("!!document.querySelector('.thread-viewport')");
    await evaluate('window.handoff()');
    await click('Handoffs');
    await until("!!document.querySelector('.thread-content button[aria-expanded=false]')");
    await evaluate("document.querySelector('.thread-content button[aria-expanded=false]').click()");
    await until("!!document.querySelector('.handoff-trace-link')");
    await evaluate("document.querySelector('.handoff-trace-link').focus()");
    win.webContents.debugger.attach();
    await win.webContents.debugger.sendCommand('Emulation.setFocusEmulationEnabled',{enabled:true});
    async function key(key, code, windowsVirtualKeyCode) {
      for (const type of ['keyDown','keyUp'])
        await win.webContents.debugger.sendCommand('Input.dispatchKeyEvent', {type,key,code,windowsVirtualKeyCode,
          text:type === 'keyDown' ? ({Enter:'\r',' ':' '}[key] || '') : ''});
    }
    await key('Enter','Enter',13);
    await until("!!document.querySelector('.handoff-trace[open]')");
    assert.equal(await evaluate("document.querySelectorAll('.handoff-trace summary').length"),20);
    await click('Next');
    await until("document.querySelector('.handoff-trace summary')?.textContent.includes('message.user_posted') && document.querySelectorAll('.handoff-trace summary').length===1");
    await evaluate("document.querySelector('.handoff-trace summary').focus()");
    await key(' ','Space',32);
    await until("document.querySelector('.handoff-trace details[open] pre')?.innerText.includes('Source [REDACTED] 19')");
    assert.match(await evaluate("document.querySelector('.handoff-trace summary').textContent"), /#\d+.*message\.user_posted.*user/);
    await key('Escape','Escape',27);
    await until("document.activeElement?.classList.contains('handoff-trace-link') && !document.querySelector('.handoff-trace')");
    app.exit(0);
  } catch(error) {
    console.error(error);
    app.exit(1);
  }
});
