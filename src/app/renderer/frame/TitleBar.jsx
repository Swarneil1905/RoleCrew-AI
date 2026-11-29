import React, { useEffect, useRef, useState } from 'react';
import { menus, shortcutLabel } from '../commands.js';

// Menu bar pattern: Left and Right move between menus, Down opens one, Escape closes it and returns to its button.
function MenuBar({ available, onCommand }) {
  const [open, setOpen] = useState(null);
  const bar = useRef(null);
  const buttons = () => [...bar.current.querySelectorAll('[role=menubar] > li > button')];
  const items = () => [...bar.current.querySelectorAll('[role=menu] [role=menuitem]:not([aria-disabled=true])')];
  useEffect(() => {
    if (open == null) return;
    items()[0]?.focus();
    function outside(event) { if (!bar.current?.contains(event.target)) setOpen(null); }
    window.addEventListener('pointerdown', outside);
    return () => window.removeEventListener('pointerdown', outside);
  }, [open]);
  function close(index = open) { setOpen(null); buttons()[index]?.focus(); }
  function barKey(event, index) {
    const count = menus.length;
    if (event.key === 'ArrowRight' || event.key === 'ArrowLeft') {
      event.preventDefault();
      const next = (index + (event.key === 'ArrowRight' ? 1 : -1) + count) % count;
      if (open != null) setOpen(next); else buttons()[next].focus();
    } else if (['ArrowDown', 'Enter', ' '].includes(event.key) && open == null) { event.preventDefault(); setOpen(index); }
    else if (event.key === 'Escape' && open != null) { event.preventDefault(); close(index); }
  }
  function menuKey(event, index) {
    const list = items(), at = list.indexOf(document.activeElement);
    const next = { ArrowDown: at + 1, ArrowUp: at - 1, Home: 0, End: list.length - 1 }[event.key];
    if (next != null) { event.preventDefault(); list[(next + list.length) % list.length]?.focus(); event.stopPropagation(); }
    if (event.key === 'Tab') setOpen(null);
  }
  function run(command, index) {
    if (!available(command)) return;
    close(index);
    onCommand(command);
  }
  return <nav className="menu-bar" aria-label="Application menu" ref={bar}><ul role="menubar" aria-label="Application menu">
    {menus.map((menu, index) => <li key={menu.name} role="none">
      <button role="menuitem" aria-haspopup="menu" aria-expanded={open === index} tabIndex={index === 0 ? 0 : -1}
        onClick={() => setOpen(open === index ? null : index)} onKeyDown={event => barKey(event, index)}
        onPointerEnter={() => { if (open != null && open !== index) setOpen(index); }}>{menu.name}</button>
      {open === index && <ul role="menu" aria-label={menu.name} className="menu-popup" onKeyDown={event => { menuKey(event, index); barKey(event, index); }}>
        {menu.items.map(command => <li key={command.id} role="none">
          <button role="menuitem" tabIndex={-1} aria-disabled={!available(command) || undefined} onClick={() => run(command, index)}>
            <span>{command.title}</span>{command.keys && <kbd>{shortcutLabel(command)}</kbd>}</button></li>)}
      </ul>}
    </li>)}
  </ul></nav>;
}

export function TitleBar({ layout, changeLayout, openPalette, available, onCommand }) {
  return <header className="titlebar">
    <img className="brand-mark" src="../brand/rolecrew.png" alt="" /><strong>RoleCrew AI</strong>
    <MenuBar available={available} onCommand={onCommand} />
    <button className="title-search" aria-haspopup="dialog" aria-keyshortcuts="Control+K" onClick={() => openPalette()}>
      <span>Search runs, crews and commands</span><kbd>Ctrl K</kbd></button>
    <div className="layout-switch" role="group" aria-label="Workspace layout">
      {['Workbench', 'Native'].map(name =>
        <button key={name} aria-pressed={layout.layout === name.toLowerCase()} onClick={() => changeLayout(name.toLowerCase())}>
          {name}
        </button>)}
    </div>
  </header>;
}
