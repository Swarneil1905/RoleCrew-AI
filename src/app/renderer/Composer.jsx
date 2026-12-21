import React, { useState } from 'react';
import { Composer as MessageBox } from '../design/components.jsx';
import { ENDED, recipientModel, defaultRecipient, hintFor, postParams, recipients, sendsOnKey } from './composer-model.mjs';
import { rerunSeed } from './run-end-model.mjs';
import './composer.css';

// The owner's message box under the thread. A message is read by its recipients at their next dispatch.
export function Composer({ run, client, refresh, onNewRun, conversation }) {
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
  const change = value => { setText(value); if (state.sent || state.error) setState({ ...state, sent: false, error: '' }); };
  if (conversation) {
    const model = recipientModel(agents, target);
    const hint = hintFor(target, agents);
    return <div className="composer conversation-composer">
      <MessageBox value={text} onChange={change} onSend={send} busy={state.busy} placeholder="Message the crew">
        <select aria-label="Send to" value={target} title={hint} disabled={state.busy}
          onChange={event => { setTo(event.target.value); setState({ ...state, sent: false, error: '' }); }}>
          {recipients(agents).map(option => <option key={option.value} value={option.value}>
            {option.value === 'all' ? option.label : '@' + option.label.replace(/^Lead · /, '')}
          </option>)}
        </select>
        {model && <span className="recipient-model" title={model}>{model}</span>}
      </MessageBox>
      <p className="composer-hint" role={state.error ? 'alert' : 'status'} data-feedback={!!state.error || state.sent || undefined}>
        {state.error || (state.sent ? 'Sent. ' : '') + hint}
      </p>
    </div>;
  }
  return <form className="composer" aria-label="Message the crew" onSubmit={event => { event.preventDefault(); send(); }}>
    <div className="composer-row">
      <label className="composer-to"><span aria-hidden="true">To</span>
        <select aria-label="Send to" value={target} onChange={event => setTo(event.target.value)}>
          {recipients(agents).map(option => <option key={option.value} value={option.value}>{option.label}</option>)}</select></label>
      <textarea aria-label="Message to the crew" rows={1} value={text} placeholder="Guide the crew or ask a question"
        onChange={event => change(event.target.value)}
        onKeyDown={event => { if (sendsOnKey(event)) { event.preventDefault(); send(); } }} />
      <button className="primary" type="submit" disabled={state.busy || !text.trim()}>Send</button>
    </div>
    <p className="composer-hint" role="status">{state.error || (state.sent ? 'Sent. ' : '') + hintFor(target, agents)}</p>
  </form>;
}
