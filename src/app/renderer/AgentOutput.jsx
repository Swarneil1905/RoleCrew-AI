import React, { createContext, useContext, useState } from 'react';
import { findLines } from './agent-output.mjs';

import { createPortal } from 'react-dom';

export const OutputHost = createContext(null);
export function OutputPortal({ output }) {
  const host = useContext(OutputHost);
  return host ? createPortal(<AgentOutputPanel output={output} />, host) : null;
}

export function AgentOutputPanel({ output }) {
  const agents = [...output.records.keys()];
  const [chosen, choose] = useState('');
  const [query, filter] = useState('');
  const [notice, setNotice] = useState('');
  const agent = agents.includes(chosen) ? chosen : agents[0];
  if (!agent) return <p>No command output recorded for this run.</p>;
  const text = output.read(agent);
  const lines = query ? findLines(text, query) : null;
  const visible = lines ? lines.join('\n') : text;
  function copy() {
    function write(event) { event.clipboardData.setData('text/plain', visible); event.preventDefault(); }
    document.addEventListener('copy', write, { once: true });
    try { setNotice(document.execCommand('copy') ? 'Copied.' : 'Select the output and use Ctrl+C to copy.'); }
    finally { document.removeEventListener('copy', write); }
  }
  return <section aria-label="Agent command output" className="agent-output">
    <div className="output-controls">
      <label>Agent <select value={agent} onChange={event => { choose(event.target.value); setNotice(''); }}>
        {agents.map(id => <option key={id}>{id}</option>)}</select></label>
      <input type="search" aria-label="Search output" placeholder="Find in output…" value={query}
        onChange={event => { filter(event.target.value); setNotice(''); }} />
      <button disabled={!visible} onClick={copy}>{query ? 'Copy matches' : 'Copy output'}</button>
      <span role="status">{notice || (lines ? lines.length + ' matching lines' : '')}</span>
    </div>
    {[...output.running].filter(([, call]) => call.agent === agent).map(([key, call]) =>
      <div key={key} role="status">Running · {call.name}</div>)}
    {output.trimmed.has(agent) && <small>Showing the most recent {output.limit} commands.</small>}
    <pre tabIndex={0} aria-label="Read-only command output">{visible || (query ? 'No matching lines.' : 'No command text recorded.')}</pre>
  </section>;
}
