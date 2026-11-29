import React from 'react';
import { DiagnosticsSettings } from './DiagnosticsSettings.jsx';

export function AppearanceSettings({ layout, updateLayout, changeLayout, resetLayout }) {
  return <div className="detail-content">
    <div className="eyebrow">PREFERENCES</div><h1>Settings</h1>
    <label>Layout<select value={layout.layout} onChange={event => changeLayout(event.target.value)}>
      <option value="workbench">Workbench</option><option value="native">Native</option>
    </select></label>
    <label>Theme<select value={layout.theme} onChange={event => updateLayout({ theme: event.target.value })}>
      <option value="system">Follow system</option><option value="dark">Dark</option><option value="light">Light</option>
    </select></label>
    <p className="muted">Layout, theme and panel sizes are saved in this desktop profile.</p>
    <button onClick={resetLayout}>Reset layout</button><DiagnosticsSettings/>
  </div>;
}
