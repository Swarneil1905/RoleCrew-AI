import React from 'react';

export function TitleBar({ layout, changeLayout, updateLayout }) {
  const native = layout.layout === 'native';
  return <header className="titlebar">
    <img className="brand-mark" src="../brand/rolecrew.png" alt="" /><strong>RoleCrew AI</strong>
    <div className="layout-switch" role="group" aria-label="Workspace layout">
      {['Workbench', 'Native'].map(name =>
        <button key={name} aria-pressed={layout.layout === name.toLowerCase()} onClick={() => changeLayout(name.toLowerCase())}>
          {name}
        </button>)}
    </div>
    <div className="title-actions">
      <button onClick={() => updateLayout({ sidebarOpen: !layout.sidebarOpen })} aria-expanded={layout.sidebarOpen}
        aria-label={native ? 'Toggle navigation labels' : 'Toggle sidebar'} title="Toggle sidebar (Ctrl+B)">
        {native ? 'Navigation' : 'Sidebar'}
      </button>
      <button onClick={() => updateLayout({ panelOpen: !layout.panelOpen })} aria-expanded={layout.panelOpen} title="Toggle bottom panel (Ctrl+J)">
        Panel
      </button>
    </div>
  </header>;
}
