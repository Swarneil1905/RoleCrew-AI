// Called directly from an owner's click. Electron denies async clipboard permission
// requests, so handle only the copy event for this command.
export function copyText(text) {
  function write(event) {
    event.clipboardData.setData('text/plain', text);
    event.preventDefault();
  }
  document.addEventListener('copy', write, { once: true });
  try { return document.execCommand('copy'); }
  catch { return false; }
  finally { document.removeEventListener('copy', write); }
}
