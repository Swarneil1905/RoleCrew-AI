import React, { useRef } from 'react';
import { Icon } from '../../design/Icon.js';
import { runState } from '../workbench-state.js';
import { runStateOf } from '../run-end-model.mjs';

export function BudgetMeter({ meter }) {
  return <span className={'budget-meter budget-' + meter.level}>{meter.ratio != null && <meter min={0} max={1} value={Math.min(1, meter.ratio)}
        low={0.5} high={0.9} optimum={0} aria-hidden="true" />}{meter.label}</span>;
}

export function Status({ state, run }) {
  const { label, icon } = run ? runStateOf(run) : runState(state);
  return <span className={`run-state state-${icon}`}><Icon name={icon} />{label}</span>;
}

export function Tabs({ items, active, onSelect, onClose, label }) {
  function move(event) {
    const closing = items.find(item => event.key === 'Delete' && item.closable && event.target.id === `${label}-${item.id}`);
    if (closing) { event.preventDefault(); onClose(closing.id); return; }
    if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return;
    event.preventDefault();
    const tabs = [...event.currentTarget.querySelectorAll('[role=tab]')];
    const index = tabs.indexOf(document.activeElement);
    const next = event.key === 'Home' ? 0 : event.key === 'End' ? tabs.length - 1
      : (index + (event.key === 'ArrowRight' ? 1 : -1) + tabs.length) % tabs.length;
    tabs[next]?.focus();
  }
  return <div className="tabs" role="tablist" aria-label={label} onKeyDown={move}>
    {items.map(item => <div className={`tab-wrap ${item.id === active ? 'selected' : ''}`} key={item.id}>
      <button role="tab" id={`${label}-${item.id}`} aria-controls={`${label}-body`} aria-selected={item.id === active}
        aria-keyshortcuts={item.closable ? 'Delete' : undefined}
        tabIndex={item.id === active ? 0 : -1} onClick={() => onSelect(item.id)}
        onAuxClick={event => { if (event.button === 1 && item.closable) { event.preventDefault(); onClose(item.id); } }}>
        {item.icon && <Icon name={item.icon} />}<span>{item.label}</span></button>
      {item.closable && <button className="tab-close" aria-label={`Close ${item.label}`} tabIndex={-1} aria-hidden="true"
        onClick={() => onClose(item.id)}>×</button>}
    </div>)}
  </div>;
}
export function ResizeHandle({ direction, value, min, max, onChange }) {
  const drag = useRef(null);
  return <div className={`resize-handle ${direction}`} role="separator" tabIndex={0}
    aria-label={direction === 'vertical' ? 'Resize sidebar' : 'Resize panel'}
    aria-orientation={direction} aria-valuemin={min} aria-valuemax={Math.round(max)} aria-valuenow={Math.round(value)}
    onKeyDown={event => {
      const positive = direction === 'vertical' ? 'ArrowRight' : 'ArrowUp';
      const negative = direction === 'vertical' ? 'ArrowLeft' : 'ArrowDown';
      if (![positive, negative, 'Home', 'End'].includes(event.key)) return;
      event.preventDefault();
      onChange(event.key === 'Home' ? min : event.key === 'End' ? max : Math.max(min, Math.min(max, value + (event.key === positive ? 16 : -16))));
    }}
    onPointerDown={event => { event.currentTarget.setPointerCapture(event.pointerId); drag.current = { x: event.clientX, y: event.clientY, value }; }}
    onPointerMove={event => { if (drag.current) onChange(Math.max(min, Math.min(max, drag.current.value +
      (direction === 'vertical' ? event.clientX - drag.current.x : drag.current.y - event.clientY)))); }}
    onPointerUp={() => { drag.current = null; }} onLostPointerCapture={() => { drag.current = null; }} />;
}
