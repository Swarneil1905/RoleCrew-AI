import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { agentHeader, agentUsage, modelProvider } from './agents-model.mjs';
import './review.css';

const providerNames = { ollama: 'Ollama', anthropic: 'Anthropic', openai: 'OpenAI', gemini: 'Gemini', deepseek: 'DeepSeek', moonshot: 'Kimi',
  codex: 'Codex', acp: 'ACP' };
const scopeNames = { builtin: 'Built in', user: 'User', repo: 'Repository' };

// Provider shown as a neutral two-letter tile with the name beside it, until UI-25 ships official provider marks.
function ProviderMark({ provider }) {
  const name = provider ? providerNames[provider] || provider : 'Set by crew';
  return <span className="agent-provider"><span className="provider-mark" aria-hidden="true">{provider ? name.slice(0, 2).toUpperCase() : '··'}</span>
    {name}</span>;
}

// Agent files from the user and repository libraries, where each is used, and an editor that validates before saving.
export function AgentsView({ client }) {
  const [agents, setAgents] = useState(null);
  const [usage, setUsage] = useState(new Map());
  const [error, setError] = useState('');
  const [open, setOpen] = useState(null); // { agentId, saved, text }
  const [pending, setPending] = useState(null);
  const [issues, setIssues] = useState(null);
  const [notice, setNotice] = useState('');
  const [busy, setBusy] = useState(false);
  const load = useCallback(async () => {
    try {
      const [{ agents: list }, { crews }] = await Promise.all([client.request('agents.list', {}), client.request('crews.list', {})]);
      setAgents(list); setUsage(agentUsage(crews)); setError('');
    } catch (reason) { setError(reason?.message || 'The agent library could not be loaded.'); }
  }, [client]);
  useEffect(() => { load(); }, [load]);
  const dirty = open && open.text !== open.saved;
  function choose(agent) {
    if (dirty && agent.agentId !== open.agentId) { setPending(agent); return; }
    setOpen({ agentId: agent.agentId, saved: agent.markdown, text: agent.markdown, scope: agent.scope });
    setPending(null); setIssues(null); setNotice('');
  }
  async function validate() {
    const { errors } = await client.request('agents.validate', { agentId: open.agentId, markdown: open.text });
    setIssues(errors);
    return errors;
  }
  async function save() {
    setBusy(true); setNotice('');
    try {
      if ((await validate()).length) return;
      await client.request('agents.save', { agentId: open.agentId, markdown: open.text });
      setOpen(current => ({ ...current, saved: current.text }));
      setNotice('Saved ' + open.agentId + '.md');
      await load();
    } catch (reason) { setIssues([{ path: open.agentId, message: reason?.message || 'The agent could not be saved.', fix: '' }]); }
    finally { setBusy(false); }
  }
  const rows = useMemo(() => (agents || []).map(agent => {
    const header = agentHeader(agent.markdown);
    const uses = usage.get(agent.agentId) || [];
    const runtimes = [...new Set(uses.map(use => use.runtime))];
    return { agent, model: header.model || 'inherit', provider: modelProvider(header.model) || (runtimes.length === 1 ? runtimes[0] : null),
      kinds: [...new Set(uses.map(use => use.kind))], runtimes, uses };
  }), [agents, usage]);
  return <div className="detail-content agents-view">
    <div className="eyebrow">LIBRARY</div><h1>Agents</h1>
    <p className="muted">Agent files from your user folder and this repository. A repository file wins over a user file with the same name.</p>
    {error && <div role="alert"><p>Couldn’t load agents. {error}</p><button onClick={load}>Retry</button></div>}
    {!error && agents === null && <p role="status" className="muted">Loading agents…</p>}
    {agents?.length === 0 && <p>No agent files yet. Create one in Crew setup or add a file to <code>.rolecrew/agents</code>.</p>}
    {!!agents?.length && <div className="agents-layout">
      <table className="agents-table" aria-label="Agent files"><thead><tr><th scope="col">Agent</th><th scope="col">Provider</th>
        <th scope="col">Model</th><th scope="col">Kind</th><th scope="col">Runtime</th><th scope="col">Used in</th></tr></thead>
        <tbody>{rows.map(({ agent, model, provider, kinds, runtimes, uses }) => <tr key={agent.agentId} data-agent-id={agent.agentId}
          aria-current={open?.agentId === agent.agentId || undefined}>
          <th scope="row"><button className="row-link" onClick={() => choose(agent)}>{agent.agentId}</button>
            <small>{scopeNames[agent.scope] || 'Library'}</small></th>
          <td><ProviderMark provider={provider} /></td><td className="mono">{model}</td><td>{kinds.join(', ') || '·'}</td>
          <td>{runtimes.map(runtime => providerNames[runtime] || runtime).join(', ') || '·'}</td>
          <td>{uses.length ? uses.map(use => use.crewId + ' (' + use.role + ')').join(', ') : 'Not used'}</td></tr>)}</tbody></table>
      {pending && <div role="group" aria-label="Unsaved changes" className="crew-actions">Discard edits to {open.agentId}?
        <button onClick={() => { setOpen(null); choose(pending); }}>Discard edits</button><button onClick={() => setPending(null)}>Keep editing</button></div>}
      {open && <section className="agent-editor" aria-label={'Edit ' + open.agentId}>
        <h2>{open.agentId}{dirty && <span className="muted"> · unsaved</span>}</h2>
        <label>Agent file<textarea aria-label={'Agent file ' + open.agentId} spellCheck={false} rows={14} value={open.text}
          onChange={event => { const text = event.target.value; setOpen(current => ({ ...current, text })); setIssues(null); setNotice(''); }} /></label>
        <div className="crew-actions"><button disabled={busy} onClick={() => validate()}>Validate</button>
          <button className="primary" disabled={busy || !dirty} onClick={save}>Save agent</button></div>
        {issues?.length === 0 && <p role="status">No problems found.</p>}
        {!!issues?.length && <ul role="alert" className="agent-issues">{issues.map((issue, index) => <li key={index}>
          <code>{issue.path}</code> {issue.message} {issue.fix && <span className="muted">{issue.fix}</span>}</li>)}</ul>}
        {notice && <p role="status">{notice}</p>}
      </section>}
    </div>}
  </div>;
}
