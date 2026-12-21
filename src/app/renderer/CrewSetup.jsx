import React, { useEffect, useRef, useState } from 'react';
import { CrewBoard } from './crew/CrewBoard.jsx';
import { boardList } from './crew/board-model.mjs';
import { CrewCanvas } from './crew/CrewCanvas.jsx';
import { CrewInspector } from './crew/CrewInspector.jsx';
import { CrewLibrary } from './crew/CrewLibrary.jsx';
import { identifier, loadCrew, newCrew } from './crew/crew-model.mjs';
import { issueAgent, providersFor } from './crew/crew-fields.mjs';
import { defaultModel } from './newrun/new-run-model.mjs';
import './crew-setup.css';
import './crew/crew-canvas.css';

export function CrewSetup({ client, connected, target, onSetUp, defaults, onUseInRun }) {
  const [board, setBoard] = useState(!target);
  const [rows, setRows] = useState([]);
  const [agents, setAgents] = useState([]), [agentModels, setAgentModels] = useState({});
  const [files, setFiles] = useState([]);
  const [attempt, setAttempt] = useState(0);
  const [loaded, setLoaded] = useState(false);
  const [file, setFile] = useState(null);
  const [doc, setDoc] = useState(() => newCrew(defaults));
  const [selected, select] = useState('');
  const [dirty, setDirty] = useState(false);
  const [pending, setPending] = useState(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [result, setResult] = useState(null);
  const [models, setModels] = useState([]);
  const [connections, setConnections] = useState([]);
  const [issues, setIssues] = useState([]);
  const [agentName, setAgentName] = useState('');
  const [creating, setCreating] = useState(false);
  const [highlight, setHighlight] = useState(null);
  const savedSelect = useRef(null), focusSaved = useRef(false), latestLoad = useRef(0);
  // A blank new crew follows Settings changed while this editor stays open in the background.
  useEffect(() => { if (!file && !dirty) setDoc(newCrew(defaults)); }, [defaults?.autonomy, defaults?.crewBudget]);
  const loadingCrew = useRef(false), handled = useRef(null);
  const [opened, setOpened] = useState(0); // Counts completed latest loads, so focus follows the crew that won.
  useEffect(() => {
    let active = true;
    setLoaded(false);
    if (!connected) return;
    Promise.all([client.request('crews.catalog', {}), client.request('crews.list', {})]).then(([catalog, list]) => {
      if (!active) return;
      const saved = boardList(list.crews);
      setRows(saved);
      if (board && !file && !dirty && saved.length) open(saved[0].id);
      setAgents(catalog.agentIds); setAgentModels(Object.fromEntries(catalog.agentModels.map(x => [x.agentId, x.model])));
      setFiles(catalog.crewIds); setLoaded(true); setError('');
    }, reason => { if (active) setError(reason.message); });
    return () => { active = false; };
  }, [attempt, client, connected]);
  useEffect(() => {
    if (!connected) return;
    Promise.all([client.request('models.list', {}), client.request('connections.list', {})])
      .then(([catalog, list]) => { setModels(catalog.models); setConnections(list.connections); }, () => {});
  }, [client, connected]);
  const data = doc.toJS({ maxAliasCount: 0 });
  // Validate the draft as it changes, so each message appears beside its field and in the summary.
  const text = String(doc);
  useEffect(() => {
    if (!connected || !loaded || !identifier.test(data.name || '')) return setIssues([]);
    let active = true;
    const timer = setTimeout(() => client.request('crews.validate', { crewId: data.name, yaml: text }).then(
      result => { if (active) setIssues(result.errors); }, () => {}), 300);
    return () => { active = false; clearTimeout(timer); };
  }, [text, connected, loaded]);
  const workers = data.subagents;
  const members = [data.main, ...workers];
  // QA-11: an agent with no model of its own runs on the same default New run picks, so the canvas can name it.
  const fallbackModel = defaultModel(models), fallback = fallbackModel ? fallbackModel.name || fallbackModel.modelId : '';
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
    setBoard(false);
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
      const next = saved ? loadCrew(saved) : newCrew(defaults);
      if (!saved) setBoard(false);
      setDoc(next); setFile(saved); select(next.getIn(['main', 'agent']));
      setDirty(false); setPending(null); setNotice(''); setError(''); setResult(null); setOpened(count => count + 1);
    } catch (reason) { if (load === latestLoad.current) { setError('Could not open ' + id + '. ' + reason.message); setPending(null); } }
    finally { if (load === latestLoad.current) { loadingCrew.current = false; setBusy(false); } }
  }
  function assign(id, main) {
    change(next => {
      if (!next.getIn(['main', 'agent'])) next.setIn(['main', 'agent'], id);
      else if (main) {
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
        setRows(previous => {
          const row = boardList([body])[0];
          return file ? previous.map(item => item.id === row.id ? row : item) : [...previous, row];
        });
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
  const patch = (where, values) => change(next => {
    for (const [key, value] of Object.entries(values))
      if (value === undefined || value === '') next.deleteIn([...where, key]); else next.setIn([...where, key], value);
  });
  const setMode = mode => change(next => {
    next.set('mode', mode);
    if (mode === 'delegation') { next.delete('speakerSelection'); next.delete('maxRounds'); next.delete('completionAgent'); }
  });
  const remove = id => { change(next => next.deleteIn(['subagents', workers.findIndex(x => x.agent === id)])); select(''); };
  if (board) return <CrewBoard rows={rows} file={file} data={data} fallback={fallback} selected={selected} select={select}
    agentModels={agentModels} connections={connections}
    open={id => dirty ? setPending(id) : open(id)} edit={() => setBoard(false)} use={onUseInRun} save={() => submit(false)}
    test={() => submit(true)} setMode={setMode} setValue={setValue} dirty={dirty} busy={busy || !loaded || pending !== null} result={result}>
    {pending !== null && <div role="group" aria-label="Unsaved changes">Discard edits to this crew?
      <button disabled={busy} onClick={() => open(pending)}>Discard edits</button>
      <button disabled={busy} onClick={() => setPending(null)}>Keep editing</button></div>}
    {error && <p role="alert">{error} <button onClick={() => setAttempt(attempt + 1)}>Reload library</button></p>}
    {!loaded && !error && <p role="status">{connected ? 'Loading crews…' : 'Waiting for the local core…'}</p>}
    {dirty && issues.map(issue => <p role="alert" key={issue.path + issue.message}>{issue.message} {issue.fix}</p>)}
    {notice && <p role="status">{notice}</p>}
  </CrewBoard>;
  return <div className="crew-setup">
    <header><h1>Crew setup</h1>
      <button disabled={busy || !loaded || pending !== null || (!file && dirty)} onClick={() => {
        if (!file && rows.length) open(rows[0].id);
        setResult(null); setBoard(true);
      }}>Back to crews</button>
      <input className="crew-name" aria-label="Crew name" readOnly={!!file} placeholder="e.g. research-crew"
        value={data.name ?? ''} onChange={e => setValue(['name'], e.target.value)} />
      <div role="group" aria-label="Mode" className="crew-mode">{[['delegation', 'Delegation'], ['huddle', 'Huddle']].map(([id, label]) =>
        <button key={id} aria-pressed={data.mode === id} onClick={() => data.mode !== id && setMode(id)}>{label}</button>)}</div>
      <span className="crew-saved muted">{file ? 'Saved as ' + file.crewId + '.yaml' + (dirty ? ' · unsaved changes' : '') : 'Not saved'}</span>
      <label className="crew-saved-select">Saved crew<select ref={savedSelect} aria-label="Saved crew" disabled={busy || !loaded}
        value={file?.crewId || ''} onChange={e => dirty ? setPending(e.target.value) : open(e.target.value)}>
        <option value="">New crew</option>{files.map(id => <option key={id} value={id}>{id}</option>)}</select></label>
      <button aria-label="Test with fake agents" disabled={busy || !loaded} onClick={() => submit(true)}>Test with fake agents</button>
 <button aria-label="Use in new run" title="Starts a run with the saved crew" disabled={busy || !loaded || !file || dirty}
        onClick={() => onUseInRun?.(file.crewId)}>Use in new run</button>
      <button className="primary" aria-label="Save crew" disabled={busy || !loaded} onClick={() => submit(false)}>Save crew</button></header>
    {dirty && pending === null && <button disabled={busy} onClick={() => setPending(file?.crewId || '')}>Reset draft</button>}
    {pending !== null && <div className="crew-actions" role="group" aria-label="Unsaved changes">Discard edits to this crew?
      <button disabled={busy} onClick={() => open(pending)}>Discard edits</button>
        <button disabled={busy} onClick={() => setPending(null)}>Keep editing</button></div>}
    {error && <p role="alert" className="error">{error}</p>}
    {!loaded && <div role="status">{connected ? error ? <button
      onClick={() => setAttempt(attempt + 1)}>Retry loading library</button> : 'Loading the agent library…' : 'Waiting for the local core…'}</div>}
    <fieldset disabled={busy || !loaded || pending !== null} className="crew-fields">
      <div className="crew-layout">
        <CrewLibrary agents={agents} members={members} agentModels={agentModels} models={models} fallback={fallback}
          highlight={highlight} onAdd={id => assign(id, false)} creating={creating}
          setCreating={setCreating} agentName={agentName} setAgentName={setAgentName} onCreate={createAgent} />
        <CrewCanvas data={data} selected={selected} onSelect={select} onMakeMain={id => assign(id, true)} onRemove={remove} fallback={fallback}
          fitKey={file?.crewId || ''}
          onDrop={id => !members.some(x => x.agent === id) && assign(id, false)} />
        <CrewInspector data={data} member={member} path={path} members={members} models={models} providers={providersFor(connections)}
          issues={issues} setValue={setValue} patch={patch} onSetUp={onSetUp} onMakeMain={id => assign(id, true)} onRemove={remove} fallback={fallback} />
      </div>
    </fieldset>
    {issues.length > 0 && <section className="crew-summary" aria-label="Validation summary">
      <h2>{issues.length === 1 ? '1 thing to fix' : issues.length + ' things to fix'}</h2>
      <ul>{issues.map(issue => <li key={issue.path + issue.message}><span>{issue.message} {issue.fix}</span>
        {issueAgent(issue, data) && <button onClick={() => select(issueAgent(issue, data))}>Show {issueAgent(issue, data)}</button>}</li>)}</ul></section>}
    {notice && <p role="status">{notice}</p>}
    {result && <section aria-label="Fake agent results" role="status"><h2>Fake agent test passed</h2>
      <p>{result.map(id => id + ' · Done').join(' / ')}</p></section>}
  </div>;
}
