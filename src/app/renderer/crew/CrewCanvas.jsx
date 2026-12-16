import React, { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { ProviderMark } from '../../design/ProviderMark.js';
import { cardFor, crewSummary, edgeLabel, edgeLayout, fitView, needsFit, rulesText, zoomBy } from './crew-model.mjs';

function Card({ card, selected, onSelect, onMakeMain, onRemove }) {
  return <div className="crew-card" role="group" aria-label={card.agent + (card.isMain ? ', main agent' : ', subagent')} data-main={card.isMain || undefined}
    data-card={card.agent} aria-current={selected || undefined}>
    <button className="crew-card-edit" aria-label={'Edit ' + card.agent} aria-pressed={selected} onClick={() => onSelect(card.agent)}>
      <span className="crew-card-head">{card.mark && <ProviderMark provider={card.mark} size={24} decorative />}
        <strong>{card.agent}</strong></span>
      <span className="crew-card-sub">{card.subtitle}</span>
      <span className="crew-badges">{card.badges.map(text => <span key={text}>{text}</span>)}</span>
    </button>
    {/* QA-11: actions belong to the selected card only, so the canvas stays quiet. The inspector has them too. */}
    {selected && !card.isMain && <span className="crew-card-actions">
      <button aria-label={'Make ' + card.agent + ' main agent'} onClick={() => onMakeMain(card.agent)}>Make main</button>
      <button aria-label={'Remove ' + card.agent} onClick={() => onRemove(card.agent)}>Remove</button></span>}
  </div>;
}

const step = 40;
// The crew on a canvas the owner can pan (drag empty space, arrow keys) and zoom (Ctrl + wheel, buttons, Fit).
// Clicking empty canvas, or Crew settings, selects the crew itself.
export function CrewCanvas({ data, selected, onSelect, onMakeMain, onRemove, onDrop, fallback = '', fitKey = '' }) {
  const root = useRef(null), viewport = useRef(null), stage = useRef(null), drag = useRef(null);
  const [over, setOver] = useState(false);
  const [view, setView] = useState({ x: 0, y: 0, scale: 1 }), [lines, setLines] = useState({});
  const workers = data.subagents;
  // Each edge runs from the main card's bottom to a subagent's top, measured from the laid-out cards (undoing the zoom).
  // Its label sits just above that subagent's card (QA-11).
  useLayoutEffect(() => {
    const box = stage.current;
    const measure = () => {
      const at = box.getBoundingClientRect(), k = at.width / box.offsetWidth || 1, lead = box.querySelector('[data-main]')?.getBoundingClientRect();
      const x = r => Math.round((r.left + r.width / 2 - at.left) / k), y = value => Math.round((value - at.top) / k);
      const next = {};
      const found = workers.map(member => [member.agent, box.querySelector(`[data-card="${CSS.escape(member.agent)}"]`)?.getBoundingClientRect()])
        .filter(([, card]) => card);
      if (lead) edgeLayout({ x: x(lead), bottom: y(lead.bottom) }, found.map(([, card]) => ({ x: x(card), top: y(card.top) })))
        .forEach((edge, i) => { next[found[i][0]] = edge; });
      setLines(previous => JSON.stringify(previous) === JSON.stringify(next) ? previous : next);
    };
    measure();
    const watch = new ResizeObserver(measure);
    watch.observe(box);
    box.querySelectorAll('[data-card]').forEach(card => watch.observe(card)); // A card that changes size moves its neighbours.
    return () => watch.disconnect();
  }, [data]);
  // A native listener, so Ctrl + wheel can stop the window from zooming instead.
  useEffect(() => {
    const box = viewport.current;
    const wheel = event => {
      if (!event.ctrlKey) return;
      event.preventDefault();
      setView(v => ({ ...v, scale: zoomBy(v.scale, event.deltaY < 0 ? 1 : -1) }));
    };
    box.addEventListener('wheel', wheel, { passive: false });
    return () => box.removeEventListener('wheel', wheel);
  }, []);
  const zoom = direction => setView(v => ({ ...v, scale: zoomBy(v.scale, direction) }));
  // The crew itself: its cards and edge labels. Not the edge layer, which spans the whole stage, padding included.
  const crewRects = () => [...(stage.current?.querySelectorAll('.crew-card, .crew-edge, .crew-empty') || [])].map(e => e.getBoundingClientRect());
  // Fit measures the crew itself, then offsets for where the crew sits inside the stage.
  const fit = () => {
    const at = stage.current.getBoundingClientRect(), parts = crewRects();
    if (!parts.length) return;
    const left = Math.min(...parts.map(r => r.left)), top = Math.min(...parts.map(r => r.top));
    const width = (Math.max(...parts.map(r => r.right)) - left) / view.scale, height = (Math.max(...parts.map(r => r.bottom)) - top) / view.scale;
    const next = fitView({ width, height }, { width: viewport.current.clientWidth, height: viewport.current.clientHeight });
    setView({ scale: next.scale, x: next.x - (left - at.left) / view.scale * next.scale, y: next.y - (top - at.top) / view.scale * next.scale });
  };
  const move = event => {
    if (event.target === viewport.current) {
      const by = { ArrowLeft: [step, 0], ArrowRight: [-step, 0], ArrowUp: [0, step], ArrowDown: [0, -step] }[event.key];
      if (by) { event.preventDefault(); setView(v => ({ ...v, x: v.x + by[0], y: v.y + by[1] })); }
      return;
    }
    const edits = [...root.current.querySelectorAll('.crew-card-edit')];
    const at = edits.indexOf(document.activeElement);
    if (at < 0) return;
    const target = { ArrowDown: at === 0 ? 1 : -1, ArrowUp: at > 0 ? 0 : -1, ArrowRight: at > 0 ? at + 1 : -1, ArrowLeft: at > 1 ? at - 1 : -1 }[event.key];
    if (target == null) return;
    event.preventDefault();
    edits[target]?.focus();
  };
  // A saved crew that does not fit opens fitted. Only on opening, so adding an agent or the owner's own zoom and pan are never undone.
  useEffect(() => {
    const frame = requestAnimationFrame(() => {
      const parts = crewRects();
      // A hidden canvas measures nothing; it keeps its view rather than fitting to zero.
      if (!parts.length || !viewport.current?.clientWidth) return;
      // Compared at 100%, whatever zoom the previous crew was left at.
      const width = (Math.max(...parts.map(r => r.right)) - Math.min(...parts.map(r => r.left))) / view.scale;
      const height = (Math.max(...parts.map(r => r.bottom)) - Math.min(...parts.map(r => r.top))) / view.scale;
      // Each opened crew starts fresh: fitted when it does not fit, otherwise at 100% where the layout puts it.
      if (needsFit({ width, height }, { width: viewport.current.clientWidth, height: viewport.current.clientHeight })) fit();
      else setView({ x: 0, y: 0, scale: 1 });
    });
    return () => cancelAnimationFrame(frame);
  }, [fitKey]);
  const empty = event => event.target === viewport.current || event.target === stage.current;
  const down = event => {
    if (!empty(event) || event.button !== 0) return;
    drag.current = { x: event.clientX - view.x, y: event.clientY - view.y, startX: event.clientX, startY: event.clientY, moved: false };
    try { event.currentTarget.setPointerCapture(event.pointerId); } catch { /* a synthetic pointer has nothing to capture */ }
  };
  const pan = event => {
    if (!drag.current) return;
    // A few pixels of jitter is still a click, which selects the crew.
    if (Math.hypot(event.clientX - drag.current.startX, event.clientY - drag.current.startY) > 4) drag.current.moved = true;
    if (!drag.current.moved) return;
    setView(v => ({ ...v, x: event.clientX - drag.current.x, y: event.clientY - drag.current.y }));
  };
  const up = () => { if (drag.current && !drag.current.moved) onSelect(''); drag.current = null; };
  const main = data.main.agent;
  const crewSelected = ![data.main, ...workers].some(member => member.agent && member.agent === selected);
  return <section className="crew-canvas" aria-label="Crew canvas" ref={root} onKeyDown={move} data-over={over || undefined}
    onDragOver={event => { event.preventDefault(); setOver(true); }} onDragLeave={() => setOver(false)}
    onDrop={event => { event.preventDefault(); setOver(false); const id = event.dataTransfer.getData('text/plain'); if (id) onDrop(id); }}>
    <p className="crew-strip">{crewSummary(data).map(text => <span key={text}>{text}</span>)}</p>
    <div className="crew-viewport" ref={viewport} tabIndex={0} role="group" aria-label="Canvas. Arrow keys pan, Ctrl and wheel zoom"
      onPointerDown={down} onPointerMove={pan} onPointerUp={up} onPointerCancel={() => { drag.current = null; }}
      onClick={event => { if (event.detail === 0 && empty(event)) onSelect(''); }}>
      <div className="crew-stage crew-tree" ref={stage} style={{ transform: `translate(${view.x}px, ${view.y}px) scale(${view.scale})` }}>
        {main ? <Card card={cardFor(data.main, true, fallback)} selected={selected === main} onSelect={onSelect} />
          : <p className="muted crew-empty">Add an agent from the library to be the main agent.</p>}
        <svg className="crew-edges" aria-hidden="true">
          {workers.map(member => lines[member.agent] && <path key={member.agent} d={lines[member.agent].d} />)}</svg>
        {workers.map(member => lines[member.agent] && <span key={member.agent} className="crew-edge" role="img"
          style={{ left: lines[member.agent].label.x, top: lines[member.agent].label.y }} title={edgeLabel(data.mode, member)}
          aria-label={main + ' to ' + member.agent + ': ' + edgeLabel(data.mode, member)}>{edgeLabel(data.mode, member)}</span>)}
        {workers.length > 0 && <ul className="crew-workers">{workers.map(member => <li key={member.agent}>
          <Card card={cardFor(member, false, fallback)} selected={selected === member.agent} onSelect={onSelect} onMakeMain={onMakeMain} onRemove={onRemove} />
        </li>)}</ul>}
        {main && workers.length === 0 && <p className="muted crew-empty">Add a subagent from the library.</p>}
      </div>
      <div className="crew-canvas-tools" role="group" aria-label="Canvas view">
        <button aria-label="Crew settings" aria-pressed={crewSelected} onClick={() => onSelect('')}>Crew settings</button>
        <span className="crew-zoom"><button aria-label="Zoom out" onClick={() => zoom(-1)}>−</button>
          <output aria-label="Zoom level">{Math.round(view.scale * 100)}%</output>
          <button aria-label="Zoom in" onClick={() => zoom(1)}>+</button><button aria-label="Fit" onClick={fit}>Fit</button></span>
      </div>
    </div>
    <p className="crew-rules"><strong>Rules for this crew</strong>{rulesText(data)}</p>
  </section>;
}
