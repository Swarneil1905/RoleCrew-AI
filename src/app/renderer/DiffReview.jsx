import React, { useEffect, useMemo, useRef, useState } from 'react';
import { useVirtualizer } from '@tanstack/react-virtual';
import { Icon } from '../design/Icon.js';
import { diffFiles, longestLine, parsePatch, readMode, resolveRevision, splitLines, writeApproval } from './diff-model.mjs';
import { DiffActions } from './DiffActions.jsx';
import './diff.css';

const states = { proposed: ['Proposed', 'waiting'], applied: ['Approved', 'done'], rejected: ['Rejected', 'blocked'], failed: ['Failed', 'failed'],
  recorded: ['Recorded', 'idle'] };
const sign = { add: '+', del: '−', context: ' ' };
const describe = { add: 'Added', del: 'Removed', context: 'Unchanged' };
const finished = new Set(['completed', 'failed', 'cancelled']);
const rowHeight = 20;
const modeKey = 'rolecrew.diff.mode';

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
  useEffect(() => { if (viewport.current) viewport.current.scrollTop = 0; }, [file.path, file.proposalId, file.seq]);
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

const unavailable = {
  citation: path => `This approval did not record which patch it asks about, so its change to ${path} cannot be identified.`,
  revision: path => `The patch this approval asks about for ${path} is not in this run's recorded history.`
};

function Revisions({ file, shown, choose, describe }) {
  if (file.revisions.length < 2) return null;
  return <div role="group" aria-label={'Revisions of ' + file.path} className="diff-revisions">{file.revisions.map((item, index) =>
    <button key={item.proposalId} aria-pressed={item.proposalId === shown.proposalId} onClick={() => choose(item)}>
      Revision {index + 1} · {describe(item)[0]}</button>)}</div>;
}

// The Diff sub-tab: changed files on the left, the selected file's patch on the right. Alt+Down and Alt+Up change file.
// A link may name a proposal (an approval's Show changes); that exact revision is shown or reported unavailable.
export function DiffReview({ proposals, revision, focusPath, focusProposal, focusSeq, onPath, runState, plainFolder, accepted, rows = [], decide }) {
  const files = useMemo(() => diffFiles(proposals), [proposals, revision, proposals.size]);
  const [target, setTarget] = useState({ path: focusPath ?? null, proposalId: focusProposal, beforeSeq: focusSeq });
  const [mode, setModeState] = useState(() => { try { return readMode(localStorage.getItem(modeKey)); } catch { return 'unified'; } });
  const setMode = next => { setModeState(next); try { localStorage.setItem(modeKey, next); } catch { /* the choice just is not kept */ } };
  const list = useRef(null);
  useEffect(() => { if (focusPath) setTarget({ path: focusPath, proposalId: focusProposal, beforeSeq: focusSeq }); }, [focusPath, focusProposal, focusSeq]);
  const wanted = target.path == null ? { missing: 'file' } : resolveRevision(files, target.path, target.proposalId, proposals, target.beforeSeq);
  const missing = wanted.missing === 'file' ? null : wanted.missing;
  const listed = files.find(item => item.path === target.path) ?? (missing ? null : files[0]);
  const shown = missing ? null : wanted.revision ?? files[0]?.revisions.at(-1);
  const show = (path, proposalId) => { setTarget({ path, proposalId }); onPath?.(path, proposalId); };
  function step(offset) {
    if (!files.length) return;
    // Focus in the patch must not fall to the page when the next file has no viewport (counts only, or unavailable).
    keepFocus.current = !!document.activeElement?.closest?.('.diff-main');
    const index = Math.max(0, Math.min(files.length - 1, files.indexOf(listed) + offset));
    show(files[index].path);
    list.current?.querySelector(`[data-path="${CSS.escape(files[index].path)}"]`)?.scrollIntoView({ block: 'nearest' });
  }
  const keepFocus = useRef(false);
  useEffect(() => {
    if (!keepFocus.current) return;
    keepFocus.current = false;
    if (!document.activeElement?.closest?.('.diff-review')) list.current?.focus();
  });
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
  if (!files.length && !missing) return <section className="diff-review" aria-label="File changes">
    <p className="diff-empty">No file changes recorded for this run. Changes appear here when an agent proposes them.</p></section>;
  const branch = !plainFolder && shown?.branch;
  function describe(item) {
    if (item?.state !== 'applied') return states[item?.state] || states.recorded;
    if (plainFolder) return accepted ? states.applied : ['In private copy', 'done'];
    return item.branch ? ['On branch', 'done'] : states.applied;
  }
  const waiting = decide ? writeApproval(rows, shown) : undefined;
  const [stateLabel, stateIcon] = describe(shown);
  return <section className="diff-review" aria-label="File changes" onKeyDown={keyDown}>
    <div className="diff-files" role="listbox" aria-label="Changed files" tabIndex={0} ref={list} onKeyDown={listKey}
      aria-activedescendant={listed ? 'diff-file-' + files.indexOf(listed) : undefined} aria-keyshortcuts="Alt+ArrowDown Alt+ArrowUp">
      {files.map((item, index) => {
        const [label, icon] = describe(item);
        return <div role="option" id={'diff-file-' + index} key={item.path} data-path={item.path} aria-selected={item === listed}
          className="diff-file" onClick={() => show(item.path)}>
          <span className={'diff-file-state state-' + icon}><Icon name={icon} /><span>{label}</span></span>
          <span className="diff-file-path" title={item.path}>{item.path}</span>
          <span className="diff-file-counts"><b className="diff-count-add">+{item.added}</b> <b className="diff-count-del">−{item.removed}</b></span>
        </div>;
      })}
    </div>
    {missing ? <div className="diff-main">
      <header className="diff-toolbar"><span role="status" className="diff-title">{target.path}</span>
        <span className="diff-file-state state-blocked"><Icon name="blocked" />Patch unavailable</span></header>
      <p className="diff-empty diff-unavailable">{unavailable[missing](target.path)}</p>
    </div> : <div className="diff-main">
      <header className="diff-toolbar">
        <span role="status" className="diff-title">{shown.path} <b className="diff-count-add">+{shown.added}</b>{' '}
          <b className="diff-count-del">−{shown.removed}</b></span>
        <span className={'diff-file-state state-' + stateIcon}><Icon name={stateIcon} />{stateLabel}</span>
        <span className="muted">Proposed by {shown.actor}{branch ? <> · branch <code>{branch}</code></> : ''}</span>
        <Revisions file={listed} shown={shown} describe={describe} choose={item => show(item.path, item.proposalId)} />
        <div role="group" aria-label="Diff layout" className="diff-modes">{[['unified', 'Unified'], ['split', 'Side by side']].map(([id, label]) =>
          <button key={id} aria-pressed={mode === id} disabled={shown.patch == null} onClick={() => setMode(id)}>{label}</button>)}</div>
        {waiting && <DiffActions key={[waiting.approvalId, shown.path, shown.proposalId].join('|')} row={waiting} decide={decide} />}
      </header>
      {shown.asRecorded && <p className="diff-note">Shown as recorded when this approval was requested. This change was updated
        afterwards; choose the file in the list to see its latest version.</p>}
      {shown.state === 'applied' && plainFolder && !accepted && <p className="diff-note">
        This change is in a private copy. Your folder hasn’t changed.</p>}
      {shown.state === 'applied' && finished.has(runState) && branch && <p className="diff-note">
        Changes stay on branch <code>{branch}</code>.</p>}
      {/* One Lines for every file: the patch viewport stays mounted, so keyboard focus survives Alt+Down and Alt+Up. */}
      <Lines file={shown} mode={mode} />
    </div>}
  </section>;
}
