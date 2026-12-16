import React from 'react';
import { folderBadge, folderNote, shortPath } from './new-run-model.mjs';

const nameOf = path => path.split(/[\\/]/).filter(Boolean).pop() || path;

// Recent workspaces plus Choose folder. Each folder is checked when it appears, so the card shows its branch before Preview run.
// QA-09: the card shows the folder name, its parent shortened, and the branch; the full path is the tooltip.
export function Workspace({ value, recent, statuses, onChange, onChoose, onRecheck }) {
  const note = value ? folderNote(statuses[value]) : null;
  return <section aria-labelledby="nr-workspace"><h2 id="nr-workspace">Workspace</h2>
    <div className="nr-workspaces" role="radiogroup" aria-label="Workspace">
      {recent.map(path => {
        const status = statuses[path], kind = folderNote(status).kind;
        return <button type="button" role="radio" key={path} aria-checked={path === value} className="nr-card nr-folder" title={path}
          onClick={() => onChange(path)}>
          <strong>{nameOf(path)}</strong><small>{shortPath(path)}</small>
          <span className={'nr-branch nr-branch-' + kind}>{folderBadge(status)}</span>
        </button>;
      })}
      {onChoose && <button type="button" className="nr-choose" onClick={onChoose}>Choose folder…</button>}
    </div>
    {!recent.length && <p className="muted">{onChoose ? 'Choose the folder your crew will work in.' : 'No folder is available to choose here.'}</p>}
    {note?.text && note.kind !== 'checking' && <p className={'nr-folder-note' + (note.kind === 'error' ? ' error' : '')} role="status">{note.text}
      {note.nested && <> <button type="button" className="link" onClick={() => onChange(note.nested)}>Use {nameOf(note.nested)}</button></>}
      {note.retry && onRecheck && <> <button type="button" className="link" onClick={() => onRecheck(value)}>Check again</button></>}</p>}
  </section>;
}
