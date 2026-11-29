const assert = require('node:assert/strict');

// Command palette and menu bar: keyboard selection, announcements, Escape, focus return and shared commands.
module.exports = async function paletteWalkthrough({ contents, js, until, key }) {
  const press = keyCode => { for (const type of ['keyDown', 'keyUp']) contents.sendInputEvent({ type, keyCode }); };
  const type = text => js(`(() => { const input = document.activeElement;
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(input, ${JSON.stringify(text)});
    input.dispatchEvent(new Event('input', { bubbles: true })); })()`);
  const status = "document.querySelector('.command-palette [role=status]').textContent";
  const openPalette = async () => {
    await key('k', true);
    await until(`document.querySelector('dialog.command-palette[open] input') === document.activeElement`);
  };
  await js(`document.querySelector('.editor-tabs [aria-selected=true]').focus()`);
  await openPalette();
  await until(`[...document.querySelectorAll('.palette-group')].map(g => g.textContent).join() === 'Runs,Crews,Commands'`);
  await type('owner entered');
  await until(`${status} === '1 result. owner-entered test prompt, run, Running.'`);
  assert.equal(await js(`document.activeElement.getAttribute('aria-activedescendant')`), await js(`document.querySelector('[role=option][aria-selected=true]').id`));
  await key('Enter');
  await until(`!document.querySelector('dialog[open]') && document.querySelector('.run-heading h1')?.textContent === 'owner-entered test prompt'`);
  assert.equal(await js(`!!document.activeElement.closest('.editor-tabs')`), true, 'Choosing a result returns focus to the opener: ' + await js('document.activeElement.outerHTML.slice(0,120)'));

  await js(`document.querySelector('.editor-tabs [aria-selected=true]').focus()`);
  await openPalette();
  await type('>tog pan');
  await until(`${status}.includes('Toggle panel, command, Ctrl+J')`);
  await key('ArrowDown');
  await key('ArrowUp');
  await until(`${status}.includes('Toggle panel')`);
  await key('Enter');
  await until(`!document.querySelector('.bottom-panel')`);
  await key('j', true);
  await until(`!!document.querySelector('.bottom-panel')`);

  const opener = "document.querySelector('.run-toolbar [data-command=\"run.pause\"]')";
  await js(`${opener}.focus()`);
  await openPalette();
  await type('second');
  await until(`${status}.startsWith('1 result. Second independent run')`);
  press('Escape');
  await until(`!document.querySelector('dialog[open]') && document.activeElement === ${opener}`);
  assert.equal(await js(`document.querySelector('.run-heading h1').textContent`), 'owner-entered test prompt', 'Escape does not run the result');

  await js(`document.querySelector('.menu-bar [role=menubar] > li:nth-child(3) > button').focus()`);
  await key('ArrowDown');
  await until(`document.activeElement.closest('[role=menu]')?.getAttribute('aria-label') === 'View'`);
  assert.equal(await js(`document.activeElement.textContent`), 'Command paletteCtrl+K');
  await key('ArrowLeft');
  await until(`document.activeElement.closest('[role=menu]')?.getAttribute('aria-label') === 'Run'`);
  assert.match(await js(`document.querySelector('[role=menu]').innerText`), /Pause or resume run\s*Ctrl\+\./);
  await key('Escape');
  await until(`document.activeElement.textContent === 'Run' && !document.querySelector('[role=menu]')`);
  await js(`document.querySelector('.menu-bar [role=menubar] > li:nth-child(4) > button').click()`);
  await until(`!!document.querySelector('[role=menu][aria-label=Help]')`);
  await js(`document.querySelector('[role=menu][aria-label=Help] button').click()`);
  await until(`document.querySelector('dialog.command-palette[open] input')?.value === '>'`);
  assert.equal(await js(`document.querySelectorAll('.palette-group').length`), 1);
  assert.ok(await js(`document.querySelectorAll('.palette-option kbd').length`) >= 15, 'Keyboard shortcuts lists every shortcut');
  press('Escape');
  await until(`!document.querySelector('dialog[open]')`);

  await js(`document.querySelector('.editor-tabs [aria-selected=true]').focus()`);
  await openPalette();
  await type('second');
  await until(`${status}.startsWith('1 result.')`);
  await js(`document.querySelector('[role=option]').click()`);
  await until(`document.querySelector('.run-heading h1')?.textContent === 'Second independent run'`);
};
