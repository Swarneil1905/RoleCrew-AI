import React, { useEffect, useId, useMemo, useRef, useState } from 'react';
import { ProviderMark, markFor } from './ProviderMark.js';
import { announce, buildOptions, moveActive } from './model-picker.js';
import './model-picker.css';

// A combobox for choosing one model. `value` is { connectionId, modelId } or null; onChange receives the model row.
export function ModelPicker({ models, providers, value, onChange, onSetUp, label = 'Model', disabled = false, showProvider = false,
  placeholder = 'Choose a model' }) {
  const id = useId();
  const input = useRef(null), list = useRef(null);
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState('');
  const [active, setActive] = useState(-1);
  const chosen = value && models.find(m => m.connectionId === value.connectionId && m.modelId === value.modelId);
  const result = useMemo(() => buildOptions(models, providers, query), [models, providers, query]);
  useEffect(() => { setActive(result.items.length ? 0 : -1); }, [query, open]);
  useEffect(() => { list.current?.querySelector('[aria-selected="true"]')?.scrollIntoView?.({ block: 'nearest' }); }, [active]);
  const current = result.items[active]; // active can lag one render behind a shrinking list
  const close = () => { setOpen(false); setQuery(''); };
  const pick = item => {
    if (!item) return;
    if (item.kind === 'setup') onSetUp?.(item.provider.id); else onChange(item.model);
    close(); input.current?.focus();
  };
  const onKeyDown = event => {
    if (event.key === 'Escape') { if (open) { event.preventDefault(); event.stopPropagation(); close(); } return; }
    if (['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) {
      event.preventDefault();
      if (!open) return setOpen(true);
      if (event.key === 'Home' || event.key === 'End') { if (query) return; }
      setActive(moveActive(active, event.key, result.items.length));
    } else if (event.key === 'Enter' && open) { event.preventDefault(); pick(current); }
    else if (event.key === 'Tab') close();
  };
  const optionId = key => id + '-' + key.replace(/[^a-zA-Z0-9-]/g, '_');
  const shown = key => result.items.findIndex(item => item.key === key) === active;
  const mark = chosen && markFor(chosen.connectionId, chosen.modelId);
  return <div className="model-picker" data-open={open || undefined}>
    <label htmlFor={id} className="model-picker-label">{label}</label>
    <div className="model-picker-field">
      {mark && !open && <ProviderMark provider={mark.provider} via={mark.via} size={20} decorative />}
      <input id={id} ref={input} role="combobox" aria-expanded={open} aria-controls={id + '-list'} aria-autocomplete="list"
        aria-activedescendant={open && current ? optionId(current.key) : undefined} disabled={disabled}
        placeholder={chosen ? undefined : placeholder} autoComplete="off"
        value={open ? query : chosen ? chosen.name : ''}
        onFocus={() => setOpen(true)} onClick={() => setOpen(true)} onBlur={event => { if (!event.currentTarget.closest('.model-picker').contains(event.relatedTarget)) close(); }}
        onChange={event => { setQuery(event.target.value); setOpen(true); }} onKeyDown={onKeyDown} />
      {showProvider && chosen && !open && <span className="model-picker-provider">{chosen.location === 'local' ? 'Local'
        : providers.find(p => p.id === chosen.connectionId)?.name || chosen.provider}</span>}
    </div>
    <div role="status" className="sr-only">{open ? announce(result) : ''}</div>
    {open && <div id={id + '-list'} role="listbox" aria-label={label + ' options'} ref={list} className="model-picker-list"
      onMouseDown={event => event.preventDefault()}>
      {result.total === 0 && !result.setup.length && <p className="muted model-picker-empty">No models match. Enable models in Models.</p>}
      {result.groups.map(group => <div key={group.provider.id} role="group" aria-labelledby={id + '-g-' + group.provider.id}>
        <div className="model-picker-group" id={id + '-g-' + group.provider.id}>
          <ProviderMark provider={group.provider.id} size={16} decorative />{group.provider.name}</div>
        {group.options.map(option => <div key={option.key} id={optionId(option.key)} role="option" className="model-picker-option"
          aria-selected={shown(option.key)} data-chosen={chosen === option.model || undefined}
          onClick={() => pick(option)} onMouseMove={() => setActive(result.items.indexOf(option))}>
          <span className="model-picker-name">{option.label}</span>
          <span className="model-picker-badges"><span>{option.context}</span>{option.tools && <span>Tools</span>}{option.vision && <span>Vision</span>}</span>
          <span className="model-picker-price">{option.price}</span>
        </div>)}
      </div>)}
      {result.hidden > 0 && <p className="muted model-picker-empty">{result.hidden} more. Type to narrow the list.</p>}
      {result.setup.length > 0 && <div role="group" aria-labelledby={id + '-setup'}>
        <div className="model-picker-group" id={id + '-setup'}>Not set up</div>
        {result.setup.map(option => <div key={option.key} id={optionId(option.key)} role="option" className="model-picker-option setup"
          aria-selected={shown(option.key)} onClick={() => pick(option)} onMouseMove={() => setActive(result.items.indexOf(option))}>
          <ProviderMark provider={option.provider.id} size={16} decorative /><span className="model-picker-name">{option.provider.name}</span>
          <span className="model-picker-price">Set up in Models</span></div>)}
      </div>}
    </div>}
  </div>;
}
