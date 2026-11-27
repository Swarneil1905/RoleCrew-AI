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
    await evaluate("document.querySelector('[role=log]').scrollTop=0");
    await until("document.body.innerText.includes('Entry 0')");
    await evaluate('window.appendActivity()');
    await until("document.querySelector('.thread-follow') !== null");
    assert.equal(await evaluate("document.querySelector('[role=log]').scrollTop"),0);
    await evaluate("document.querySelector('.thread-follow').click()");
    await until("document.body.innerText.includes('Later entry')");
    await evaluate("Array.from(document.querySelectorAll('button')).find(b=>b.textContent==='Tools').click()");
    await until("document.querySelector('button[aria-expanded=false]') !== null");
    assert.equal(await evaluate("document.body.innerText.includes('document-input')"),false);
    await evaluate("document.querySelector('button[aria-expanded=false]').click()");
    await until("document.body.innerText.includes('document-input')");
    console.log('Bounded thread verified');
    app.exit(0);
  } catch(error) {
    console.error(error);
    app.exit(1);
  }
});
