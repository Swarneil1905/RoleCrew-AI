import React, { useState } from 'react';
import { ENDED, hintFor, postParams, recipients, sendsOnKey } from './composer-model.mjs';
import './composer.css';

// The owner's message box under the thread. A message is read by its recipients at their next dispatch.
export function Composer({ run, client, refresh }) {
  const [to, setTo] = useState('all');
  const [text, setText] = useState('');
  const [state, setState] = useState({ busy: false, error: '', sent: false });
  const ended = ENDED.has(run.state);
  const agents = run.agents || [];
  const target = agents.some(agent => agent.agentId === to) ? to : 'all';
  async function send() {
    if (ended || state.busy || !text.trim()) return;
    setState({ busy: true, error: '', sent: false });
    try {
      await client.request('runs.postMessage', postParams(run.runId, target, text));
      setText(''); setState({ busy: false, error: '', sent: true });
      await refresh?.();
    } catch (reason) { setState({ busy: false, error: reason?.message || 'Could not send the message.', sent: false }); }
  }
  return <form className="composer" aria-label="Message the crew" onSubmit={event => { event.preventDefault(); send(); }}>
    <div className="composer-row">
      <label className="composer-to"><span className="sr-only">Send to</span>
        <select aria-label="Send to" value={target} disabled={ended} onChange={event => setTo(event.target.value)}>
          {recipients(agents).map(option => <option key={option.value} value={option.value}>{option.label}</option>)}</select></label>
      <textarea aria-label="Message to the crew" rows={1} value={text} disabled={ended} placeholder={ended ? 'This run has ended.' : 'Write to the crew…'}
        onChange={event => { setText(event.target.value); if (state.sent) setState({ ...state, sent: false }); }}
        onKeyDown={event => { if (sendsOnKey(event)) { event.preventDefault(); send(); } }} />
      <button className="primary" type="submit" disabled={ended || state.busy || !text.trim()}>Send</button>
    </div>
    <p className="composer-hint" role="status">{state.error || (state.sent ? 'Sent. ' : '') + (ended ? 'Messages are closed.' : hintFor(target, agents))}</p>
  </form>;
}
