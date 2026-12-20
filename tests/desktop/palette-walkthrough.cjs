const assert = require('node:assert/strict');

// Command palette: keyboard selection, announcements, Escape, focus return and the command list that replaced the menu bar.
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
  await js(`document.querySelector('.runs-list-head .rc-btn').focus()`);
  await openPalette();
  await until(`[...document.querySelectorAll('.palette-group')].map(g => g.textContent).join() === 'Runs,Crews,Commands'`);
  await type('owner entered');
  await until(`${status} === '1 result. Owner-entered test prompt, run, Running.'`);
  assert.equal(await js(`document.activeElement.getAttribute('aria-activedescendant')`), await js(`document.querySelector('[role=option][aria-selected=true]').id`));
  await key('Enter');
  await until(`!document.querySelector('dialog[open]') && document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === 'Owner-entered test prompt'`);
  assert.equal(await js(`!!document.activeElement.closest('.runs-list-head')`), true, 'Choosing a result returns focus to the opener: ' + await js('document.activeElement.outerHTML.slice(0,120)'));

  await js(`document.querySelector('.runs-list-head .rc-btn').focus()`);
  await openPalette();
  await type('>tog side');
  await until(`${status}.includes('Toggle sidebar, command, Ctrl+B')`);
  await key('ArrowDown');
  await key('ArrowUp');
  await until(`${status}.includes('Toggle sidebar')`);
  await key('Enter');
  await until(`!document.querySelector('.sidebar')`);
  await key('b', true);
  await until(`!!document.querySelector('.sidebar')`);

  const opener = "document.querySelector('.run-frame-title [data-command=\"run.pause\"]')";
  await js(`${opener}.focus()`);
  await openPalette();
  await type('second');
  await until(`${status}.startsWith('1 result. Second independent run')`);
  press('Escape');
  await until(`!document.querySelector('dialog[open]') && document.activeElement === ${opener}`);
  assert.equal(await js(`document.querySelector('.run-frame-title h1, .run-heading h1').textContent`), 'Owner-entered test prompt', 'Escape does not run the result');

  // v0.3 has no menu bar (RD-04). Typing > lists every command with its shortcut, as the Help menu used to.
  await openPalette();
  await type('>');
  await until(`[...document.querySelectorAll('.palette-option')].some(o => /Pause or resume run\\s*Ctrl\\+\\./.test(o.innerText))`);
  assert.equal(await js(`document.querySelectorAll('.palette-group').length`), 1);
  assert.ok(await js(`document.querySelectorAll('.palette-option kbd').length`) >= 15, 'Keyboard shortcuts lists every shortcut');
  press('Escape');
  await until(`!document.querySelector('dialog[open]')`);

  await js(`document.querySelector('.runs-list-head .rc-btn').focus()`);
  await openPalette();
  await type('second');
  await until(`${status}.startsWith('1 result.')`);
  await js(`document.querySelector('[role=option]').click()`);
  await until(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === 'Second independent run'`);
};
