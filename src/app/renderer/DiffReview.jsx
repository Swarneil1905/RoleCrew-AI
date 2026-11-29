import React, { useEffect, useMemo, useRef, useState } from 'react';
import { parsePatch, splitLines } from './diff-model.mjs';
import './diff.css';

const labels = { proposed: 'Proposed', applied: 'Applied', rejected: 'Rejected', failed: 'Failed', recorded: 'Recorded' };
const sign = { add: '+', del: '−', context: ' ' };
const describe = { add: 'Added', del: 'Removed', context: 'Context' };
function Line({ row, side }) {
  if (!row) return <td className="diff-blank" />;
  const num = side === 'before' ? row.left : row.right;
  return <td className={'diff-line diff-' + row.kind}>
    <span className="sr-only">{describe[row.kind]} </span>
    {side === 'both' ? <><span className="line-no">{row.left}</span><span className="line-no">{row.right}</span></> : <span className="line-no">{num}</span>}
    <span className="line-sign" aria-hidden="true">{sign[row.kind]}</span><code>{row.text}</code>
  </td>;
}

// Latest change set that touches a file, so a deep link opens the version an approval refers to.
const holding = (proposals, path) => [...proposals.values()].findLast(proposal => proposal.files.has(path))?.id;

export function DiffReview({ proposals, close, focusPath, onPath }) {
  const [selected, select] = useState(() => holding(proposals, focusPath) ?? [...proposals.keys()].at(-1));
  const [path, choosePath] = useState(focusPath ?? null);
  const setPath = next => { choosePath(next); if (next) onPath?.(next); };
  useEffect(() => {
    const id = holding(proposals, focusPath);
    if (id) { select(id); choosePath(focusPath); }
  }, [focusPath, proposals.size]);
  const [mode, setMode] = useState('Inline');
  const viewport = useRef(null), closeButton = useRef(null);
  const proposal = proposals.get(selected) ?? [...proposals.values()].at(-1);
  const files = proposal ? [...proposal.files.values()] : [];
  const file = proposal?.files.get(path) ?? files[0];
  const lines = useMemo(() => parsePatch(file?.patch ?? ''), [file?.patch]);
  const pairs = useMemo(() => mode === 'Side by side' ? splitLines(lines) : [], [lines, mode]);
  useEffect(() => { if (close) closeButton.current?.focus(); }, []);
  useEffect(() => { if (viewport.current) viewport.current.scrollTop = 0; }, [file?.path, proposal?.id]);
  function step(offset) {
    if (!files.length) return;
    setPath(files[Math.max(0, Math.min(files.length - 1, files.indexOf(file) + offset))].path);
  }
  const latestStep = useRef(step);
  latestStep.current = step;
  useEffect(() => {
    const listener = event => {
      const offset = { 'diff.next': 1, 'diff.previous': -1 }[event.detail.id];
      if (offset) latestStep.current(offset);
    };
    window.addEventListener('rolecrew:command', listener);
    return () => window.removeEventListener('rolecrew:command', listener);
  }, []);
  function navigate(event) {
    if (event.key === 'Escape' && close) { event.preventDefault(); close(); return; }
    if (!event.altKey || !['ArrowDown','ArrowUp'].includes(event.key) || !files.length) return;
    event.preventDefault();
    step(event.key === 'ArrowDown' ? 1 : -1);
  }
  function changeMode(next) {
    if (mode === next) return;
    const el = viewport.current;
    const ratio = el ? el.scrollTop / Math.max(1, el.scrollHeight - el.clientHeight) : 0;
    setMode(next);
    requestAnimationFrame(() => { if (el) el.scrollTop = ratio * (el.scrollHeight - el.clientHeight); });
  }
  return <aside className="diff-review" aria-label="File changes" onKeyDown={navigate}>
    <header><h2>File changes</h2>{close && <button ref={closeButton} aria-label="Close file changes" onClick={close}>×</button>}</header>
    {!proposal ? <p>No file changes recorded for this run.</p> : <>
      <div className="diff-controls"><label>Change set <select value={proposal.id} onChange={e => { select(e.target.value); setPath(null); }}>
        {[...proposals.values()].map((p,i) => <option key={p.id} value={p.id}>{i+1} · {p.actor} · {labels[p.state]}</option>)}
      </select></label>
      {file && <label>File <select aria-keyshortcuts="Alt+ArrowDown Alt+ArrowUp" value={file.path} onChange={e => setPath(e.target.value)}>
        {files.map(f => <option key={f.path} value={f.path}>{f.path} (+{f.added} −{f.removed})</option>)}
      </select></label>}</div>
      {!file ? <p>This change set contains no file changes.</p> : <>
        <div className="diff-toolbar">
          <span role="status">{file.path} <b className="diff-count-add">+{file.added}</b> <b className="diff-count-del">−{file.removed}</b></span>
          <div role="group" aria-label="Diff layout">{['Inline','Side by side'].map(value => <button key={value} aria-pressed={mode === value}
            disabled={file.patch == null} title={file.patch == null ? 'Patch text unavailable' : value}
              onClick={() => changeMode(value)}>{value}</button>)}</div></div>
        <div className="diff-viewport" ref={viewport} tabIndex={0} aria-label="Patch lines">
          {file.patch == null ? <p>Only the change counts were recorded for this file.</p> : !lines.length ? <p>No changed lines.</p> :
            <table aria-label={mode + ' patch'}><thead>
              <tr>{(mode === 'Inline' ? ['Before / After'] : ['Before','After']).map(title => <th scope="col" key={title}>{title}</th>)}</tr></thead><tbody>
            {mode === 'Inline' ? lines.map((row,i) => <tr key={i}>{row.kind === 'meta' ? <td
              className="diff-marker">{row.text}</td> : <Line row={row} side="both"/>}</tr>) :
              pairs.map((pair,i) => <tr key={i}>{pair.meta ? <td colSpan={2} className="diff-marker">{pair.meta.text}</td> : <>
                <Line row={pair.before} side="before"/><Line row={pair.after} side="after"/></>}</tr>)}
          </tbody></table>}</div>
      </>}
      {proposal.branch && <p>Changes stay on branch {proposal.branch}.</p>}
    </>}
  </aside>;
}
