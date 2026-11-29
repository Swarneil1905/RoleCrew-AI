import React, { useEffect, useMemo, useRef, useState } from 'react';
import { useVirtualizer } from '@tanstack/react-virtual';
import { Icon } from '../design/Icon.js';
import { diffFiles, longestLine, parsePatch, splitLines } from './diff-model.mjs';
import './diff.css';

const states = { proposed: ['Proposed', 'waiting'], applied: ['Applied', 'done'], rejected: ['Rejected', 'blocked'], failed: ['Failed', 'failed'],
  recorded: ['Recorded', 'idle'] };
const sign = { add: '+', del: '−', context: ' ' };
const describe = { add: 'Added', del: 'Removed', context: 'Unchanged' };
const finished = new Set(['completed', 'failed', 'cancelled']);
const rowHeight = 20;

function Side({ row, number }) {
  if (!row) return <><span className="line-no" role="cell" /><span className="diff-cell diff-blank" role="cell" /></>;
  return <><span className="line-no" role="cell">{number(row)}</span>
    <span className={'diff-cell diff-' + row.kind} role="cell"><span className="sr-only">{describe[row.kind]} </span>
      <span className="line-sign" aria-hidden="true">{sign[row.kind]}</span>{row.text}</span></>;
}

function Lines({ file, mode }) {
  const viewport = useRef(null);
  const lines = useMemo(() => parsePatch(file.patch ?? ''), [file.patch]);
  const rows = useMemo(() => mode === 'split' ? splitLines(lines) : lines, [lines, mode]);
  // Fixed-height rows keep a 2,000-line patch at a few dozen DOM nodes while scrolling.
  const virtual = useVirtualizer({ count: rows.length, getScrollElement: () => viewport.current, estimateSize: () => rowHeight, overscan: 20 });
  useEffect(() => { if (viewport.current) viewport.current.scrollTop = 0; }, [file.path, file.proposalId]);
  if (file.patch == null) return <p className="diff-empty">Only the change counts were recorded for this file.</p>;
  if (!lines.length) return <p className="diff-empty">No changed lines.</p>;
  const width = `calc(${longestLine(lines) * (mode === 'split' ? 2 : 1)}ch + ${mode === 'split' ? 22 : 16}ch)`;
  return <div className="diff-viewport" ref={viewport} tabIndex={0} role="table" aria-rowcount={rows.length}
    aria-label={(mode === 'split' ? 'Side-by-side' : 'Unified') + ' patch for ' + file.path}>
    <div className="diff-rows" style={{ height: virtual.getTotalSize(), minWidth: width }}>
      {virtual.getVirtualItems().map(item => {
        const row = rows[item.index];
        const meta = row.meta ?? (row.kind === 'meta' ? row : null);
        return <div key={item.key} role="row" aria-rowindex={item.index + 1} className={'diff-row ' + mode + (meta ? ' diff-hunk' : '')}
          style={{ transform: `translateY(${item.start}px)` }}>
          {meta ? <span role="cell" className="diff-marker">{meta.text}</span> : mode === 'split'
            ? <><Side row={row.before} number={r => r.left} /><Side row={row.after} number={r => r.right} /></>
            : <><span className="line-no" role="cell">{row.left}</span><Side row={row} number={r => r.right} /></>}
        </div>;
      })}
    </div>
  </div>;
}

// The Diff sub-tab: changed files on the left, the selected file's patch on the right. Alt+Down and Alt+Up change file.
export function DiffReview({ proposals, revision, focusPath, onPath, runState, runBranch }) {
  const files = useMemo(() => diffFiles(proposals), [proposals, revision, proposals.size]);
  const [path, choosePath] = useState(focusPath ?? null);
  const [mode, setMode] = useState('unified');
  const list = useRef(null);
  useEffect(() => { if (focusPath) choosePath(focusPath); }, [focusPath]);
  const file = files.find(item => item.path === path) ?? files[0];
  const setPath = next => { choosePath(next); onPath?.(next); };
  function step(offset) {
    if (!files.length) return;
    const index = Math.max(0, Math.min(files.length - 1, files.indexOf(file) + offset));
    setPath(files[index].path);
    list.current?.querySelector(`[data-path="${CSS.escape(files[index].path)}"]`)?.scrollIntoView({ block: 'nearest' });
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
  function keyDown(event) {
    if (event.altKey && ['ArrowDown', 'ArrowUp'].includes(event.key)) { event.preventDefault(); step(event.key === 'ArrowDown' ? 1 : -1); }
  }
  function listKey(event) {
    const offset = { ArrowDown: 1, ArrowUp: -1, Home: -files.length, End: files.length }[event.key];
    if (offset && !event.altKey) { event.preventDefault(); step(offset); }
  }
  if (!files.length) return <section className="diff-review" aria-label="File changes">
    <p className="diff-empty">No file changes recorded for this run. Changes appear here when an agent proposes them.</p></section>;
  const branch = file.branch ?? runBranch;
  const [stateLabel, stateIcon] = states[file.state] || states.recorded;
  return <section className="diff-review" aria-label="File changes" onKeyDown={keyDown}>
    <div className="diff-files" role="listbox" aria-label="Changed files" tabIndex={0} ref={list} onKeyDown={listKey}
      aria-activedescendant={'diff-file-' + files.indexOf(file)} aria-keyshortcuts="Alt+ArrowDown Alt+ArrowUp">
      {files.map((item, index) => {
        const [label, icon] = states[item.state] || states.recorded;
        return <div role="option" id={'diff-file-' + index} key={item.path} data-path={item.path} aria-selected={item === file}
          className="diff-file" onClick={() => setPath(item.path)}>
          <span className={'diff-file-state state-' + icon}><Icon name={icon} /><span>{label}</span></span>
          <span className="diff-file-path" title={item.path}>{item.path}</span>
          <span className="diff-file-counts"><b className="diff-count-add">+{item.added}</b> <b className="diff-count-del">−{item.removed}</b></span>
        </div>;
      })}
    </div>
    <div className="diff-main">
      <header className="diff-toolbar">
        <span role="status" className="diff-title">{file.path} <b className="diff-count-add">+{file.added}</b>{' '}
          <b className="diff-count-del">−{file.removed}</b></span>
        <span className={'diff-file-state state-' + stateIcon}><Icon name={stateIcon} />{stateLabel}</span>
        <span className="muted">Proposed by {file.actor}{branch ? <> · branch <code>{branch}</code></> : ''}</span>
        <div role="group" aria-label="Diff layout" className="diff-modes">{[['unified', 'Unified'], ['split', 'Side by side']].map(([id, label]) =>
          <button key={id} aria-pressed={mode === id} disabled={file.patch == null} onClick={() => setMode(id)}>{label}</button>)}</div>
      </header>
      {finished.has(runState) && <p className="diff-note">
        {branch ? <>Changes stay on branch <code>{branch}</code>.</> : 'Changes stay on their worktree branch.'}</p>}
      <Lines key={file.proposalId + ':' + file.path} file={file} mode={mode} />
    </div>
  </section>;
}
