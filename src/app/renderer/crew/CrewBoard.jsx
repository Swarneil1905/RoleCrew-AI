import React, { useEffect, useState } from 'react';
import { AgentTile, Button, PlaybackButton, Segmented, StepTrack, Switch } from '../../design/components.jsx';
import { nodesFor, ownerFor, playback } from './board-model.mjs';
import { CrewGraph } from './CrewGraph.jsx';
import './crew-board.css';

const modes = [{ value: 'delegation', label: 'Delegation' }, { value: 'huddle', label: 'Huddle' }];

function AgentDetails({ nodes, index, select, edit, update, data, busy }) {
  const { name, type, role, member, model } = nodes[index];
  const links = index ? [{ ...nodes[0], connection: 'Lead' }] : [...nodes.slice(1), ownerFor(data.autonomy)];
  const asks = data.autonomy === 'approve-everything';
  return <aside aria-label="Agent details" className="crew-details" inert={busy}>
    <header><AgentTile role={role} size={36} /><div><strong>{name}</strong><div className="rc-type">{type}</div></div></header>
    <label><span className="rc-label">Role</span>
      <textarea rows={3} maxLength={16000} value={member.instructions || ''} onChange={event => update('instructions', event.target.value)} />
    </label>
    <div className="board-model"><div className="rc-label">Model</div>
      <button type="button" onClick={() => { select(name); edit(); }}><span className="rc-mono">{model || 'Choose a model'}</span>Edit model</button></div>
    <div><div className="rc-label">Permissions</div>
      <div className="board-permission"><div>Write files{asks && <div>Asks you first</div>}</div>
        <Switch label="Write files" checked={member.access === 'write'} onChange={on => update('access', on ? 'write' : 'read')} /></div></div>
    <div><div className="rc-label">Connections</div>
      {links.map(link => {
        const content = <><AgentTile role={link.role} size={22} /><span>{link.name}</span><span>{link.connection}</span></>;
        return link.member ? <button className="board-link" key={link.name} onClick={() => select(link.name)}>{content}</button>
          : <div className="board-link" key={link.name}>{content}</div>;
      })}
    </div>
  </aside>;
}

function Rehearsal({ owner, nodes, selected, select, result, test, busy }) {
  const [step, setStep] = useState(0);
  const [playing, setPlaying] = useState(false);
  const replay = playback(nodes, result, step);
  const end = step === replay.steps.length - 1;
  useEffect(() => {
    setStep(0);
    setPlaying(!!result);
  }, [result]);
  useEffect(() => {
    if (!playing || !result || end) return;
    const timer = setTimeout(() => setStep(n => n + 1), 1800);
    return () => clearTimeout(timer);
  }, [playing, result, step, end]);
  return <>
    <CrewGraph owner={owner} nodes={nodes} selected={selected} select={select} replay={replay} paused={!playing || end} />
    <div className="crew-replay" role="group" aria-label="Test run">
      <PlaybackButton playing={playing && !end} disabled={busy} onClick={() => !result || end ? test() : setPlaying(!playing)} />
      <div>Test run<div>Fake agents, no files written</div></div>
      <StepTrack steps={replay.steps} index={result ? step : -1} />
      <Button variant="ghost" size={30} onClick={test} disabled={busy || !result}>Restart</Button>
    </div>
  </>;
}

export function CrewBoard({ rows, file, data, fallback, agentModels, connections, selected, select, open, edit, use, save, test,
  setMode, setValue, dirty, busy, result, children }) {
  const nodes = nodesFor(data, fallback, agentModels, connections.map(item => item.connectionId));
  const index = Math.max(0, nodes.findIndex(node => node.name === selected));
  const path = index ? ['subagents', index - 1] : ['main'];
  const name = rows.find(row => row.id === file?.crewId)?.name || file?.crewId;
  const description = data.mode === 'huddle' ? 'The lead delegates and the agents take turns' : 'The lead delegates tasks to the agents';
  return <div className="crew-board rc">
    <aside className="board-list" aria-label="Saved crews">
      <header><h1>Crews</h1><Button size={30} disabled={busy} onClick={() => open('')}>New crew</Button></header>
      {rows.map(row => <button key={row.id} disabled={busy} aria-pressed={row.id === file?.crewId} onClick={() => open(row.id)}>
        <span>{row.name}</span><span>{row.detail}</span>
      </button>)}
      {!rows.length && !busy && <p>No saved crews. Choose New crew to create one.</p>}
    </aside>
    <div className="board-center">
      {children}
      {file && <>
        <header inert={busy}>
          <div><h2><button title="Edit crew" aria-label={'Edit crew ' + name} onClick={edit}>{name}</button></h2>
            <div>{description}</div></div>
          <Segmented label="Mode" options={modes} value={data.mode} size="md" onChange={value => value !== data.mode && setMode(value)} />
          {dirty && <Button size={30} onClick={() => open(file.crewId)}>Reset draft</Button>}
          <Button variant="primary" size={30} disabled={busy} onClick={dirty ? save : () => use(file.crewId)}>
            {dirty ? 'Save crew' : 'Use in a run'}</Button>
        </header>
        <Rehearsal key={file.crewId} owner={ownerFor(data.autonomy)} nodes={nodes} selected={nodes[index].name}
          select={select} result={result} test={test} busy={busy} />
      </>}
    </div>
    {file && <AgentDetails busy={busy} nodes={nodes} index={index} select={select} edit={edit} data={data}
      update={(key, value) => setValue([...path, key], value)} />}
  </div>;
}
