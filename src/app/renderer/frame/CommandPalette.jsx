import React, { useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { searchPalette } from '../commands.js';
import '../palette.css';

// A modal listbox: the input keeps focus, arrows move the active option, Enter runs it and Escape closes.
export function CommandPalette({ initialQuery = '', data, available, onChoose, onClose, onClosed }) {
  const dialog = useRef(null), list = useRef(null);
  const [query, setQuery] = useState(initialQuery);
  const [active, setActive] = useState(0);
  const results = useMemo(() => searchPalette(query, data), [query, data]);
  const current = results[Math.min(active, results.length - 1)];
  // Close during the commit so the page is no longer inert when the Workbench moves focus back.
  useLayoutEffect(() => {
    const element = dialog.current;
    element.showModal();
    return () => { element.close(); onClosed?.(); };
  }, []);
  useEffect(() => { setActive(0); }, [query]);
  useEffect(() => {
    if (current) list.current?.querySelector('#' + CSS.escape(optionId(current)))?.scrollIntoView({ block: 'nearest' });
  }, [current]);
  const enabled = item => !item.command || available(item.command);
  function choose(item) { if (item && enabled(item)) onChoose(item); }
  function keyDown(event) {
    const last = results.length - 1;
    const next = { ArrowDown: active + 1, ArrowUp: active - 1, Home: 0, End: last, PageDown: active + 8, PageUp: active - 8 }[event.key];
    if (next != null && results.length && !(event.target.value && ['Home', 'End'].includes(event.key))) {
      event.preventDefault();
      setActive(event.key === 'ArrowDown' && active >= last ? 0 : event.key === 'ArrowUp' && active <= 0 ? last : Math.max(0, Math.min(last, next)));
    }
    if (event.key === 'Enter') { event.preventDefault(); choose(current); }
  }
  const announcement = !results.length ? 'No results.' : `${results.length} ${results.length === 1 ? 'result' : 'results'}. `
    + `${current.label}, ${current.group === 'Commands' ? 'command' : current.group.slice(0, -1).toLowerCase()}`
    + (enabled(current) ? '' : ', unavailable') + (current.detail ? ', ' + current.detail : '') + '.';
  let group = null;
  return <dialog ref={dialog} className="command-palette" aria-label="Command palette"
    onCancel={event => { event.preventDefault(); onClose(); }}
    onMouseDown={event => { if (event.target === dialog.current) onClose(); }}>
    <input role="combobox" aria-expanded="true" aria-controls="palette-results" aria-autocomplete="list" autoFocus
      aria-activedescendant={current ? optionId(current) : undefined} aria-label="Search runs, crews and commands"
      placeholder="Search runs, crews and commands" value={query} spellCheck={false}
      onChange={event => setQuery(event.target.value)} onKeyDown={keyDown} />
    <div id="palette-results" role="listbox" aria-label="Results" ref={list}>
      {!results.length && <p className="palette-empty">No matching runs, crews, agents or commands.</p>}
      {results.map((item, index) => {
        const heading = item.group !== group && (group = item.group);
        return <React.Fragment key={item.id}>
          {heading && <div className="palette-group" role="presentation">{heading}</div>}
          <div role="option" id={optionId(item)} aria-selected={item === current} aria-disabled={!enabled(item) || undefined}
            className="palette-option" onMouseMove={() => setActive(index)} onClick={() => choose(item)}>
            <span className="palette-label">{item.label}</span>
            {item.detail && (item.command ? <kbd>{item.detail}</kbd> : <span className="palette-detail">{item.detail}</span>)}
            {!enabled(item) && <span className="palette-detail">Unavailable</span>}
          </div>
        </React.Fragment>;
      })}
    </div>
    <div className="sr-only" role="status" aria-live="polite">{announcement}</div>
  </dialog>;
}

const optionId = item => 'palette-' + item.id.replace(/[^\w-]/g, '_');
