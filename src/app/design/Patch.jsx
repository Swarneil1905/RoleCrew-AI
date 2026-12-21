import React, { useState } from 'react';
import { Button, FileMark } from './components.jsx';
import './patch.css';

function Line({ line, right }) {
  if (!line) return <span />;
  const sign = { add: '+ ', del: '- ' }[line.kind];
  return <span className="rc-patch-line" data-kind={line.kind}>
    <span>{right ? line.right : line.left ?? line.right}</span><span>{sign}{line.text}</span>
  </span>;
}

// A file header always links to the full change, even when the recorded proposal only includes counts.
export function Patch({ path, added, removed, collapsed, onOpen, rows, pairs, unavailable }) {
  const [open, setOpen] = useState(!collapsed);
  const [split, setSplit] = useState(false);
  return <div className="rc-patch">
    <div className="rc-patch-head">
      <FileMark />
      <button type="button" className="rc-patch-path" data-changes onClick={onOpen} title="Open changes in run">{path}</button>
      {added != null && <span className="rc-mono">+{added}</span>}
      {removed != null && <span className="rc-mono">−{removed}</span>}
      {!unavailable && open && rows.length > 0 && <Button size={28} variant="ghost" onClick={() => setSplit(!split)}>{split ? 'Unified' : 'Side by side'}</Button>}
      {!unavailable && collapsed && <Button size={28} variant="ghost" aria-expanded={open} onClick={() => setOpen(!open)}>{open ? 'Hide' : 'Show'}</Button>}
    </div>
    {open && !unavailable && (rows.length ? <code className="rc-patch-body" tabIndex={0} aria-label={path}>
      {split ? pairs.map((pair, i) => pair.meta ? <Line key={i} line={pair.meta} /> : <span className="rc-patch-split" key={i}>
        <Line line={pair.before} /><Line line={pair.after} right />
      </span>) : rows.map((line, i) => <Line key={i} line={line} />)}
    </code> : <p>No patch was recorded for this file.</p>)}
  </div>;
}
