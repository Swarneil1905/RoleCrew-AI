import React from 'react';
import { CommandSearch, Segmented } from '../../design/components.jsx';
import './shell.css';

// v0.3 title bar (RD-04): brand, command search and the layout switch. Every menu command lives in the command palette
// (Ctrl K, or type > for the full list with shortcuts), so the bar carries no menus.
export function TitleBar({ layout, changeLayout, openPalette }) {
  return <header className="rc titlebar rc-titlebar">
    <div className="rc-brand"><img src="../brand/rolecrew.png" alt="" /><span>RoleCrew AI</span></div>
    <CommandSearch onOpen={() => openPalette()} />
    <Segmented label="Workspace layout" value={layout.layout} onChange={changeLayout}
      options={[{ value: 'workbench', label: 'Workbench' }, { value: 'native', label: 'Native' }]} />
  </header>;
}
