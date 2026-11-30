import React, { useEffect, useRef, useState } from 'react';
import { Document, isMap, isSeq, parseDocument } from 'yaml';
import { Icon } from '../design/Icon.js';
import './crew-setup.css';

const newCrew = () => new Document({ name: '', mode: 'delegation', maxTokens: 16000, main: { agent: '', access: 'write' }, subagents: [] });
const identifier = /^[a-z0-9][a-z0-9-]{0,63}$/;

function loadCrew(file) {
  const doc = parseDocument(file.yaml, { uniqueKeys: true });
  if (doc.errors.length) throw new Error(doc.errors[0].message);
  const main = doc.get('main');
  const workers = doc.get('subagents');
  if (!isMap(main) || !isSeq(workers) || !workers.items.every(isMap) ||
      [main, ...workers.items].some(member => typeof member.get('agent') !== 'string'))
    throw new Error('This crew file needs a main agent and a list of subagents.');
  const value = doc.toJS({ maxAliasCount: 0 });
  if (typeof value.name !== 'string' || typeof value.mode !== 'string' ||
      (value.autonomy != null && typeof value.autonomy !== 'string') ||
      (value.completionAgent != null && typeof value.completionAgent !== 'string') ||
      (value.maxTokens != null && !Number.isSafeInteger(value.maxTokens)) ||
      [value.main, ...value.subagents].some(member =>
        ['access', 'worktree', 'runtime', 'instructions'].some(key => member[key] != null && typeof member[key] !== 'string')))
    throw new Error('Check the field types in the crew YAML before opening it.');
  return doc;
}

export function CrewSetup({ client, connected, target }) {
  const [agents, setAgents] = useState([]);
  const [files, setFiles] = useState([]);
  const [attempt, setAttempt] = useState(0);
  const [loaded, setLoaded] = useState(false);
  const [file, setFile] = useState(null);
  const [doc, setDoc] = useState(newCrew);
  const [selected, select] = useState('');
  const [dirty, setDirty] = useState(false);
  const [pending, setPending] = useState(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [result, setResult] = useState(null);
  const [agentName, setAgentName] = useState('');
  const [creating, setCreating] = useState(false);
  const [highlight, setHighlight] = useState(null);
  const savedSelect = useRef(null), focusSaved = useRef(false), latestLoad = useRef(0);
  const loadingCrew = useRef(false), handled = useRef(null);
  const [opened, setOpened] = useState(0); // Counts completed latest loads, so focus follows the crew that won.
  useEffect(() => {
    let active = true;
    setLoaded(false);
    if (!connected) return;
    client.request('crews.catalog', {}).then(catalog => {
      if (active) { setAgents(catalog.agentIds); setFiles(catalog.crewIds); setLoaded(true); setError(''); }
    }, reason => { if (active) setError(reason.message); });
    return () => { active = false; };
  }, [attempt, client, connected]);
  const data = doc.toJS({ maxAliasCount: 0 });
  const workers = data.subagents;
  const members = [data.main, ...workers];
  const index = members.findIndex(member => member.agent && member.agent === selected);
  const member = members[index];
  const path = index === 0 ? ['main'] : ['subagents', index - 1];
  function change(edit) {
    const next = doc.clone();
    edit(next);
    setDoc(next); setDirty(true); setError(''); setNotice(''); setResult(null);
  }
  // The palette names a saved crew (open it, or ask first when there are unsaved edits) or a library agent (show it).
  // A save, test or create in flight owns the form until it settles; a palette choice waits for it (the form stays locked),
  // while a crew that is only loading is superseded.
  useEffect(() => {
    if (!target || !loaded || handled.current === target || (busy && !loadingCrew.current)) return;
    handled.current = target;
    if (target.crewId) {
      setHighlight(null);
      focusSaved.current = true;
      // Always load when clean: an earlier, slower selection may still be loading even if this crew is the one on screen.
      if (!dirty) open(target.crewId); else if (target.crewId !== file?.crewId) setPending(target.crewId);
      return;
    }
    // A newer palette choice of an agent supersedes a crew still loading: drop that load and its pending focus.
    if (loadingCrew.current) { latestLoad.current++; loadingCrew.current = false; setBusy(false); }
    focusSaved.current = false;
    setHighlight(target.agentId);
    if (members.some(member => member.agent === target.agentId)) select(target.agentId);
    if (!document.querySelector('dialog[open]')) document.querySelector(`[data-agent-id="${CSS.escape(target.agentId)}"]`)?.focus();
  }, [target, loaded, busy]);
  // The select is disabled while a crew loads; focus it once the latest load completes, if the palette has closed
  // (otherwise the palette focuses it as it closes).
  useEffect(() => {
    if (!opened || busy || !focusSaved.current || document.querySelector('dialog[open]')) return;
    focusSaved.current = false;
    savedSelect.current?.focus();
  }, [opened, busy]);
  function setValue(path, value) {
    change(next => { if (value === '') next.deleteIn(path); else next.setIn(path, value); });
  }
  async function open(id) {
    // Only the latest selection may apply its result or end the loading state; earlier loads can finish later.
    const load = ++latestLoad.current;
    loadingCrew.current = true;
    setBusy(true);
    try {
      const saved = id ? await client.request('crews.get', { crewId: id }) : null;
      if (load !== latestLoad.current) return;
      const next = saved ? loadCrew(saved) : newCrew();
      setDoc(next); setFile(saved); select(next.getIn(['main', 'agent']));
      setDirty(false); setPending(null); setNotice(''); setError(''); setResult(null); setOpened(count => count + 1);
    } catch (reason) { if (load === latestLoad.current) { setError('Could not open ' + id + '. ' + reason.message); setPending(null); } }
    finally { if (load === latestLoad.current) { loadingCrew.current = false; setBusy(false); } }
  }
  function assign(id, main) {
    change(next => {
      if (main) {
        const old = next.get('main');
        const worker = workers.findIndex(member => member.agent === id);
        const lead = worker >= 0 ? next.getIn(['subagents', worker])
          : next.createNode({ agent: id, access: old.get('agent') ? 'read' : 'write', worktree: old.get('worktree') || 'main' });
        if (worker >= 0) next.deleteIn(['subagents', worker]);
        if (old.get('agent')) next.addIn(['subagents'], old);
        next.set('main', lead);
      } else next.addIn(['subagents'], next.createNode({ agent: id, access: 'read', worktree: data.main.worktree || 'main' }));
    });
    select(id);
  }
  async function submit(test) {
    setBusy(true); setError(''); setNotice(''); setResult(null);
    try {
      const body = { crewId: data.name || '', yaml: String(doc) };
      if (!identifier.test(body.crewId)) throw new Error('Give the crew a name using 1–64 lowercase letters, digits or hyphens.');
      const { errors } = await client.request('crews.validate', body);
      if (errors.length) throw new Error(errors.map(issue => issue.path + ' · ' + issue.message + ' ' + issue.fix).join('\n'));
      if (test) setResult((await client.request('crews.test', body)).agents);
      else {
        await client.request('crews.save', { ...body, ...(file ? { expectedYaml: file.yaml } : { createOnly: true }) });
        setFile(body); setFiles(previous => [...previous.filter(id => id !== body.crewId), body.crewId].sort());
        setDirty(false); setNotice('Saved ' + body.crewId + '.yaml');
      }
    } catch (reason) { setError(reason.message); }
    finally { setBusy(false); }
  }
  async function createAgent(event) {
    event.preventDefault(); setBusy(true); setError(''); setNotice('');
    try {
      if (!identifier.test(agentName)) throw new Error('Use 1–64 lowercase letters, digits or hyphens for the agent name.');
      const agent = { agentId: agentName, markdown: '---\nname: "' + agentName + '"\ndescription: "Crew member ' + agentName + '"\n---\n' };
      await client.request('agents.save', { ...agent, createOnly: true });
      setAgents(previous => [...previous, agent.agentId].sort()); setAgentName(''); setCreating(false); setNotice('Saved ' + agent.agentId + '.md');
    } catch (reason) { setError(reason.message); }
    finally { setBusy(false); }
  }
  const row = (who, main) => who.agent ? <div className="crew-member" key={who.agent}>
    <button className="crew-member-name" aria-label={'Edit ' + who.agent} aria-pressed={selected === who.agent} onClick={() => select(who.agent)}>
      <Icon name="crews" /><strong>{who.agent}</strong><small>{who.access === 'write' ? 'Writer' : 'Read only'} · {who.worktree || 'main'}</small>
    </button>
    {!main && <><button aria-label={'Make ' + who.agent + ' main agent'} onClick={() => assign(who.agent, true)}>Make main</button>
      <button aria-label={'Remove ' + who.agent}
        onClick={() => { change(next => next.deleteIn(['subagents',
          workers.findIndex(x => x.agent === who.agent)])); select(data.main.agent); }}>Remove</button></>}
  </div> : <p className="muted">Choose a main agent from the library.</p>;
  return <div className="crew-setup">
    <header><h1>Crew setup</h1>
      <label>Saved crew<select ref={savedSelect} aria-label="Saved crew" disabled={busy || !loaded}
        value={file?.crewId || ''} onChange={e => dirty ? setPending(e.target.value) : open(e.target.value)}>
      <option value="">New crew</option>{files.map(id => <option key={id} value={id}>{id}</option>)}</select></label></header>
    {dirty && pending === null && <button disabled={busy} onClick={() => setPending(file?.crewId || '')}>Reset draft</button>}
    {pending !== null && <div className="crew-actions" role="group" aria-label="Unsaved changes">Discard edits to this crew?
      <button disabled={busy} onClick={() => open(pending)}>Discard edits</button>
        <button disabled={busy} onClick={() => setPending(null)}>Keep editing</button></div>}
    {error && <p role="alert" className="error">{error}</p>}
    {!loaded && <div role="status">{connected ? error ? <button
      onClick={() => setAttempt(attempt + 1)}>Retry loading library</button> : 'Loading the agent library…' : 'Waiting for the local core…'}</div>}
    <fieldset disabled={busy || !loaded || pending !== null} className="crew-fields">
      <div className="crew-layout">
        <section className="crew-library"><h2>Agent library</h2>
          {agents.length === 0 && <p className="muted">Create an agent to start your crew.</p>}
          {agents.map(id => <div className="crew-library-row" key={id} data-agent-id={id} tabIndex={-1}
            aria-current={highlight === id || undefined}><strong>{id}</strong>
            {members.some(x => x.agent === id) ? <small>In this crew</small> : <div className="crew-actions">
              <button aria-label={'Set ' + id + ' as main agent'} onClick={() => assign(id, true)}>Set main</button>
              <button aria-label={'Add ' + id + ' as subagent'} onClick={() => assign(id, false)}>Add subagent</button></div>}</div>)}
          {creating ? <form onSubmit={createAgent}>
            <label>New agent name<input required value={agentName} onChange={e => setAgentName(e.target.value)} /></label>
            <div className="crew-actions"><button type="submit">Save agent</button>
              <button type="button" onClick={() => setCreating(false)}>Cancel</button></div></form>
            : <button onClick={() => setCreating(true)}>New agent</button>}
        </section>
        <section className="crew-roster"><h2>Roster</h2>
          <label>Crew name<input aria-label="Crew name" readOnly={!!file} placeholder="e.g. research-crew"
            value={data.name ?? ''} onChange={e => setValue(['name'], e.target.value)} /></label>
          <label>Mode<select aria-label="Mode" value={data.mode} onChange={e => change(next => {
            next.set('mode', e.target.value);
            if (e.target.value === 'delegation') { next.delete('speakerSelection'); next.delete('maxRounds'); next.delete('completionAgent'); }
          })}><option value="delegation">Delegation</option><option value="huddle">Huddle</option></select></label>
          {data.mode === 'huddle' && <label>Speaker selection<select aria-label="Speaker selection"
            value={data.speakerSelection ?? ''} onChange={e => setValue(['speakerSelection'], e.target.value)}>
            <option value="">Default (round robin)</option><option value="round-robin">Round robin</option>
            <option value="rule-based">Rule based (first mention)</option><option value="model-selected">Model selected</option>
          </select></label>}
          {data.mode === 'huddle' && <label>Who can complete the huddle<select aria-label="Who can complete the huddle"
            value={data.completionAgent ?? ''} onChange={e => setValue(['completionAgent'], e.target.value)}>
            <option value="">Any member</option>
            {data.completionAgent && !members.some(m => m.agent === data.completionAgent) && <option
              value={data.completionAgent}>{data.completionAgent} (removed from roster)</option>}
            {members.filter(m => m.agent).map(m => <option key={m.agent} value={m.agent}>{m.agent}</option>)}
          </select></label>}
          {data.mode === 'huddle' && <label>Maximum rounds<input aria-label="Maximum rounds" type="number" min="1" max="100" step="1"
            placeholder="1" value={data.maxRounds ?? ''}
              onChange={e => setValue(['maxRounds'], e.target.value === '' ? '' : Number(e.target.value))} /></label>}
          <h3>Main agent</h3>{row(data.main, true)}
          <h3>Subagents</h3>{workers.length ? workers.map(who => row(who, false)) : <p className="muted">Add a subagent from the library.</p>}
        </section>
        <section className="crew-inspector"><h2>Inspector</h2>
          <label>Autonomy<select aria-label="Autonomy" value={data.autonomy || 'approve-key-steps'} onChange={e => setValue(['autonomy'], e.target.value)}>
            <option value="watch-only">Watch only</option><option value="approve-key-steps">Approve key steps</option>
              <option value="approve-everything">Approve everything</option></select></label>
          <label>Crew token budget<input aria-label="Crew token budget" type="number" min="1" step="1" placeholder="16000"
            value={data.maxTokens ?? ''} onChange={e => setValue(['maxTokens'], e.target.value === '' ? '' : Number(e.target.value))} /></label>
          {member && <><h3>{member.agent}</h3>
            <label>Runtime<select aria-label="Runtime" value={member.runtime || ''} onChange={e => setValue([...path, 'runtime'], e.target.value)}>
              <option value="">Default (Ollama)</option><option value="ollama">Ollama</option>
                <option value="codex">Codex app-server</option><option value="acp">ACP</option></select></label>
            {['acp', 'codex'].includes(member.runtime)
              && <small>The local run launcher currently supports Ollama. You can rehearse this configuration with fake agents.</small>}
            <label>Write access<select aria-label="Write access" value={member.access || 'read'}
              onChange={e => setValue([...path, 'access'], e.target.value)}>
                <option value="read">Read only</option><option value="write">Writer</option></select></label>
            <label>Worktree<input aria-label="Worktree" placeholder="main" value={member.worktree ?? ''}
              onChange={e => setValue([...path, 'worktree'], e.target.value)} /></label>
            <label>Instructions<textarea aria-label="Instructions" rows={4} value={member.instructions || ''}
              onChange={e => setValue([...path, 'instructions'], e.target.value)} /></label>
          </>}
        </section>
      </div>
      <div className="crew-actions crew-footer"><button aria-label="Test with fake agents" onClick={() => submit(true)}>Test with fake agents</button>
        <button className="primary" aria-label="Save crew" onClick={() => submit(false)}>Save crew</button></div>
    </fieldset>
    {notice && <p role="status">{notice}</p>}
    {result && <section aria-label="Fake agent results" role="status"><h2>Fake agent test passed</h2>
      <p>{result.map(id => id + ' · Done').join(' / ')}</p></section>}
  </div>;
}
