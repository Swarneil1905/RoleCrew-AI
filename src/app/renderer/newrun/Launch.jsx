import React, { useState } from 'react';
import { AgentTile, Button, Card, DownMark, FolderMark, Kbd, ModelStrength, NextMark } from '../../design/components.jsx';
import { approvalText, capability, choices, folderName, strength, tile } from './launch-model.mjs';
import { costRange, describeCrew, folderNote, modeLabel, money } from './new-run-model.mjs';
import { LaunchDialogs } from './LaunchDialogs.jsx';
import { Dashboard } from '../home/Dashboard.jsx';
import './launch.css';

function Tiles({ card }) {
  return <span className="launch-tiles">{card.members.map(member => <AgentTile key={member.agent} size={22} role={tile(member.agent)} />)}</span>;
}

function StarterCards({ cards, card, setCrewId, openCrew, show }) {
  const list = choices(cards, card.id);
  return <Card className="starter">
    <header><h2>{cards.length + 1 > list.length
      ? <button type="button" aria-haspopup="dialog" title="Choose from all crews" onClick={() => show('crews')}>Crew</button>
      : 'Crew'}</h2>
      <button type="button" className="launch-link" onClick={() => openCrew(card.id)}>Edit crews</button>
    </header>
    <div className="launch-choices" role="radiogroup" aria-label="Crew">{list.map(item =>
      <button type="button" role="radio" key={item.id} aria-checked={item.id === card.id} aria-label={item.name} onClick={() => setCrewId(item.id)}>
        <span><Tiles card={item} /><small>{modeLabel(item.mode)}</small></span><strong>{item.name}</strong>
        <span>{item.id ? describeCrew(item) : 'One model works on the goal on its own.'}</span>
      </button>)}</div>
  </Card>;
}

function Summary({ card, modelApproval, model, workspace, ready, cost, busy, show, rounds, budget }) {
  return <aside className="rc-card launch-summary">
    <h2>{ready ? 'Ready to start' : 'Run summary'}</h2>
    <div>
      <div>Crew<span><Tiles card={card} />{card.name}</span></div>
      <div>Model<span className="rc-mono">{model}</span></div>
      <div>Workspace<span>{folderName(workspace)}</span></div>
      <div>Asks you before<span>{approvalText(!!workspace, card, modelApproval)}</span></div>
      <div>Cost<span data-free={cost === 'Free · local'}>{cost}</span></div>
      {rounds && <div>Round limit<span>{rounds}</span></div>}
      {budget && <div>Budget<span>{budget.maxTokens.toLocaleString('en-US')} tokens{Number(budget.maxUsd) > 0 && ' · $' + budget.maxUsd}</span></div>}
    </div>
    <hr />
    <Button variant="primary" type="submit" aria-keyshortcuts="Control+Enter" disabled={busy}>Start run <Kbd hidden>Ctrl ↵</Kbd></Button>
    <button type="button" className="launch-link" onClick={() => show('preview')}>Preview what will be sent</button>
  </aside>;
}

const suggestions = ['Review a pull request', 'Write a brief from a spreadsheet', 'Debate a decision', 'Summarize a folder'];

function Composer({ card, workspace, goal, setGoal, model, level, cost, show, busy, touch }) {
  return <>
    <div className="goal-box">
      <textarea onBlur={() => touch('goal')} aria-label="Goal" placeholder="Describe the goal in a sentence or two" value={goal} rows={3}
        onChange={e => setGoal(e.target.value)} />
      <div>
        <Button size={32} aria-label={'Crew ' + card.name} onClick={() => show('crews')}>
          <Tiles card={card} />{card.name}{card.id && ' crew'}<DownMark size={12} /></Button>
        <Button size={32} aria-label={'Workspace ' + folderName(workspace)} onClick={() => show('workspace')}>
          <FolderMark />{folderName(workspace)}</Button>
        <Button size={32} aria-label={'Model ' + model} onClick={() => show('models')}><ModelStrength level={level} label="" />{model}</Button>
        <span>{cost}</span>
        <Button type="submit" size={36} variant="primary" disabled={busy}>Start run <NextMark /></Button>
      </div>
    </div>
    <div className="launch-suggestions">{suggestions.map(text =>
      <Button key={text} size={30} onClick={event => {
        setGoal(text);
        event.currentTarget.form.querySelector('textarea').focus();
      }}>{text}</Button>)}</div>
  </>;
}

function Options({ workspace, statuses, show, level, model, lead, touched, submitted }) {
  const status = statuses[workspace];
  const note = workspace && folderNote(status);
  return <div className="launch-options">
    <Card><h2>Model</h2>
      <button type="button" aria-label={'Model ' + model} onClick={() => show('models')}>
        <ModelStrength level={level} label="" /><span className="rc-mono">{model}</span><small>{capability(lead)}</small><DownMark />
      </button>
      <small>Each agent can use its own model in Crews.</small></Card>
    <Card><h2>Workspace</h2>
      <button type="button" aria-label={'Workspace ' + folderName(workspace)} onClick={() => show('workspace')}>
        <FolderMark size={16} /><span>{folderName(workspace)}</span><small className="rc-mono">{status?.branch}</small>
      </button>
      <small>{!workspace || (note.kind === 'error' && !touched.workspace && !submitted) ? 'Optional for text-only goals.' : note.kind === 'repo'
        ? 'Git repo. Changes go to a new branch you review.' : note.text}</small></Card>
  </div>;
}

export function Launch(props) {
  const { home, card, goal, setGoal, workspace, statuses, rows, issues, error, loadError, missing, busy, touched, touch, submitted,
    approved, consent, onApprove, start } = props;
  const [panel, show] = useState('');
  const lead = rows[0]?.model;
  const model = lead?.modelId || 'Choose a model';
  const range = costRange(rows, card.maxTokens);
  const cost = !lead ? 'Unknown' : ({ local: 'Free · local', unknown: 'Price unknown', account: 'CLI account' }[range.kind]
    || money(range.low) + '–' + money(range.high));
  const shared = { ...props, lead, model, level: strength(lead), cost, show };
  const invalid = !rows.length && (touched.crew || submitted) ? 'Check this crew in Crews.' : issues[0]?.text
    || ((submitted || touched.workspace) && workspace && folderNote(statuses[workspace]).kind === 'error' && folderNote(statuses[workspace]).text);
  const message = error || loadError || (missing && 'Couldn’t find ' + missing + '. Choose a saved crew.')
    || ((submitted || touched.goal) && !goal.trim() && 'Enter a goal.') || ((submitted || touched.crew || touched.model || touched.workspace) && invalid);
  const feedback = <>
    {message && <p role="alert">{message}</p>}
    {consent && <label><input type="checkbox" checked={approved} onChange={e => onApprove(e.target.checked)} /> {consent}</label>}
  </>;
  return <>
    <form className={'rc launch ' + (home ? 'launch-home home' : 'launch-form new-run')} onSubmit={start}
      aria-label={home ? 'Home' : 'New run'} onKeyDown={event => {
        if (event.ctrlKey && event.key === 'Enter') { event.preventDefault(); event.currentTarget.requestSubmit(); }
      }}>
      {home ? <>
        <div className="launch-heading"><h1>What should your crew work on?</h1>
          <p>{props.modelApproval === 'never' ? 'Model calls can send data to cloud providers without asking again.'
            : 'Agents run on this computer. Nothing is sent anywhere without your approval.'}</p></div>
        <Composer {...shared} />
        {feedback}
        <Dashboard {...props} show={show} />
      </> : <>
        <div className="launch-fields">
          <div><small>Runs / New</small><h1>New run</h1></div>
          <Card><label htmlFor="launch-goal">Goal</label>
            <textarea rows={3} id="launch-goal" value={goal} onChange={e => setGoal(e.target.value)} onBlur={() => touch('goal')} />
            <small>Be specific about what done looks like. The crew reads this first.</small>
          </Card>
          <StarterCards {...shared} />
          <Options {...shared} />
          {feedback}
        </div>
        <Summary {...shared} ready={props.ready && !error} />
      </>}
    </form>
    <LaunchDialogs panel={panel} close={() => show('')} values={props} />
  </>;
}
