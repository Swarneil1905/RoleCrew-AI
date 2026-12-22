import React, { useState } from 'react';
import { Button } from '../design/components.jsx';
import { ending, mergeCommands, rerunSeed } from './run-end-model.mjs';
import './run-ending.css';

const words = { accept: 'Accept result', keep: 'Keep changes', raise: 'Run again with more rounds' };
const label = (name, run) => name === 'raise' && run.endReason === 'budget' ? 'Run again with a larger budget' : words[name];

// What happened and the next step for a finished run. Accepting is the only way a run becomes Done.
export function RunEnding({ run, client, refresh, onNewRun }) {
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const [copied, setCopied] = useState('');
  const end = ending(run);
  if (run.replyIssue) return <div className="run-ending" role="status" aria-label="Reply problem"><p>{run.replyIssue}</p></div>;
  if (!end) return null;
  const commands = mergeCommands(run);
  async function accept() {
    setBusy(true);
    setError('');
    try { await client.request('runs.accept', { runId: run.runId }); await refresh(); }
    catch (reason) { setError(reason?.message || 'The result could not be accepted.'); }
    finally { setBusy(false); }
  }
  function copy(command, code) {
    // Copy the visible command as a native selection. Leave it selected for Ctrl+C on failure.
    const selection = window.getSelection();
    let ok = false;
    try {
      selection.selectAllChildren(code);
      ok = selection.toString() === command && document.execCommand('copy');
    } catch { ok = false; }
    if (ok) selection.removeAllRanges();
    setCopied(ok ? command : '');
    setError(ok ? '' : 'Couldn’t copy the command. Select it and press Ctrl+C.');
  }
  const act = { accept, keep: accept, raise: () => onNewRun(rerunSeed(run, true)) };
  return <div className="run-ending" role="status" aria-label="How this run ended">
    <p>{end.text}</p>
    {end.actions.map(name => <Button key={name} size={30} variant={name === 'raise' ? 'default' : 'primary'}
      disabled={busy} onClick={act[name]}>{label(name, run)}</Button>)}
    {commands.length > 0 && <div className="merge-commands">
      <span>To merge, run this in your repository on the branch you want to update.</span>
      {commands.map(({ branch, command }) => <div key={branch}>
        <code>{command}</code>
        <Button size={28} aria-label={commands.length > 1 ? 'Copy merge command for ' + branch : 'Copy merge command'}
          onClick={event => copy(command, event.currentTarget.previousElementSibling)}>{copied === command ? 'Copied' : 'Copy merge command'}</Button>
      </div>)}
    </div>}
    {error && <p role="alert" className="error">{error}</p>}
  </div>;
}
