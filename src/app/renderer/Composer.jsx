import React, { useState } from 'react';
import { ENDED, defaultRecipient, hintFor, postParams, recipients, sendsOnKey } from './composer-model.mjs';
import { rerunSeed } from './run-end-model.mjs';
import './composer.css';

// The owner's message box under the thread. A message is read by its recipients at their next dispatch.
export function Composer({ run, client, refresh, onNewRun }) {
  const [to, setTo] = useState(null);
  const [text, setText] = useState('');
  const [state, setState] = useState({ busy: false, error: '', sent: false });
  const ended = ENDED.has(run.state);
  const agents = run.agents || [];
  const target = to === 'all' || agents.some(agent => agent.agentId === to) ? to : defaultRecipient(agents);
  async function send() {
    if (ended || state.busy || !text.trim()) return;
    setState({ busy: true, error: '', sent: false });
    try {
      await client.request('runs.postMessage', postParams(run.runId, target, text));
      setText(''); setState({ busy: false, error: '', sent: true });
      await refresh?.();
    } catch (reason) { setState({ busy: false, error: reason?.message || 'Could not send the message.', sent: false }); }
  }
  // A finished run takes no messages, so the box gives way to the one thing left to do with its goal.
  if (ended) return <div className="composer">
    <button className="primary" onClick={() => onNewRun?.(rerunSeed(run, false))}>Run again with this goal</button>
    {text.trim() && <p className="composer-hint" role="status">The run ended before this was sent: {text}</p>}</div>;
  return <form className="composer" aria-label="Message the crew" onSubmit={event => { event.preventDefault(); send(); }}>
    <div className="composer-row">
      <label className="composer-to"><span aria-hidden="true">To</span>
        <select aria-label="Send to" value={target} onChange={event => setTo(event.target.value)}>
          {recipients(agents).map(option => <option key={option.value} value={option.value}>{option.label}</option>)}</select></label>
      <textarea aria-label="Message to the crew" rows={1} value={text} placeholder="Guide the crew or ask a question"
        onChange={event => { setText(event.target.value); if (state.sent) setState({ ...state, sent: false }); }}
        onKeyDown={event => { if (sendsOnKey(event)) { event.preventDefault(); send(); } }} />
      <button className="primary" type="submit" disabled={state.busy || !text.trim()}>Send</button>
    </div>
    <p className="composer-hint" role="status">{state.error || (state.sent ? 'Sent. ' : '') + hintFor(target, agents)}</p>
  </form>;
}
