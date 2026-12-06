import React from 'react';

// Recent workspaces plus Choose folder. The folder dialog lives in the main process and returns only the path.
export function Workspace({ value, recent, onChange, onChoose }) {
  return <section aria-labelledby="nr-workspace"><h2 id="nr-workspace">Workspace</h2>
    <div className="nr-workspaces" role="radiogroup" aria-label="Workspace">
      {recent.map(path => <button type="button" role="radio" key={path} aria-checked={path === value} className="nr-card"
        onClick={() => onChange(path)}><strong>{path.split(/[\/]/).filter(Boolean).pop() || path}</strong><small>{path}</small></button>)}
      {onChoose && <button type="button" className="nr-choose" onClick={onChoose}>Choose folder…</button>}
    </div>
    {!recent.length && <p className="muted">{onChoose ? 'Choose the folder your crew will work in.' : 'No folder is available to choose here.'}</p>}
  </section>;
}
