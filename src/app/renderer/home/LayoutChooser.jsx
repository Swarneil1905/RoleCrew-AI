import React from 'react';
import './chooser.css';

const choices = [
  { id: 'workbench', name: 'Workbench', note: 'For engineers: runs, diffs and traces side by side.' },
  { id: 'native', name: 'Native', note: 'For analysts: a runs table with details and briefings.' }
];

// One screen before setup. Skip keeps Workbench; the choice can be changed later from the title bar.
export function LayoutChooser({ onChoose }) {
  return <main className="chooser" aria-labelledby="chooser-title">
    <h1 id="chooser-title">How do you want to work?</h1>
    <p>You can change this any time from the title bar.</p>
    <div className="chooser-options">{choices.map(choice => <button key={choice.id} onClick={() => onChoose(choice.id)}>
      <span className={'chooser-shot ' + choice.id} aria-hidden="true" /><strong>{choice.name}</strong><span>{choice.note}</span></button>)}</div>
    <button className="chooser-skip" onClick={() => onChoose('workbench')}>Skip</button>
  </main>;
}
